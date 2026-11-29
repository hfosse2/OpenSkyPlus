using System;
using System.Collections.Generic;
using System.IO;
using System.Net.Sockets;
using System.Text;
using System.Threading;
using System.Threading.Tasks;
using Newtonsoft.Json;
using OpenSkyPlusApi;

namespace GSPro4OSP;

public delegate void NotificationConnectionStatus();

internal static class ConnectionManager
{
    private const string DefaultHostname = "127.0.0.1";
    private const int DefaultPort = 921;
    private const int DefaultRetryDelay = 30000;

    private static readonly SemaphoreSlim SendLock = new(1, 1);
    private static readonly object StateLock = new();

    private static Action<string, LogLevels> _log;

    private static TcpClient _client;
    private static NetworkStream _stream;
    private static volatile bool _shuttingDown;

    private static string Hostname { get; set; } = DefaultHostname;
    private static int Port { get; set; } = DefaultPort;
    private static int MaxRetries { get; set; } = -1;
    private static int RetryDelay { get; set; } = DefaultRetryDelay;

    public static event NotificationConnectionStatus MessageConnected;

    public static void Initialize()
    {
        _log = GsPro4Osp.Logger;

        var config = ConfigurationManager.Configuration ?? new PluginSettings();

        if (string.IsNullOrWhiteSpace(config.Hostname))
        {
            _log($"Hostname not specified in config, defaulting to {DefaultHostname}", LogLevels.Warning);
            Hostname = DefaultHostname;
        }
        else
        {
            Hostname = config.Hostname;
        }

        if (config.Port is <= 0 or > 65535)
        {
            _log($"Port '{config.Port}' in config is invalid, defaulting to {DefaultPort}", LogLevels.Warning);
            Port = DefaultPort;
        }
        else
        {
            Port = config.Port;
        }

        MaxRetries = config.MaxRetries;

        if (config.RetryDelay <= 0)
        {
            _log($"RetryDelay '{config.RetryDelay}' in config is invalid, defaulting to {DefaultRetryDelay}ms",
                LogLevels.Warning);
            RetryDelay = DefaultRetryDelay;
        }
        else
        {
            RetryDelay = config.RetryDelay;
        }

        AppDomain.CurrentDomain.ProcessExit += CurrentDomain_ProcessExit;

        if (config.PuttingModeClubs == null || config.PuttingModeClubs.Length == 0)
        {
            _log("PuttingModeClubs not specified in config, defaulting to \"PT\"", LogLevels.Warning);
            config.PuttingModeClubs = ["PT"];
        }

        _log(
            $"DistanceToPtMode: {config.DistanceToPtMode}, PuttingModeClubs: {string.Join(",", config.PuttingModeClubs)}",
            LogLevels.Info);
    }

    public static async Task Connect()
    {
        var attempt = 0;

        while (!_shuttingDown && (MaxRetries == -1 || attempt < MaxRetries))
        {
            attempt++;
            try
            {
                _log(
                    $"Connecting to GSPro API. {(MaxRetries == -1 ? "Will try indefinitely." : $"Attempt {attempt}/{MaxRetries}")}",
                    LogLevels.Info);

                var client = new TcpClient();
                await client.ConnectAsync(Hostname, Port);

                lock (StateLock)
                {
                    _client = client;
                    _stream = client.GetStream();
                }

                MessageConnected?.Invoke();
                _log("Connected to GSPro!", LogLevels.Info);

                await SendAsync(new GsProRequest
                {
                    ShotDataOptions = new ShotDataOptions
                    {
                        IsHeartBeat = true,
                        LaunchMonitorIsReady = GsPro4Osp.Instance?.IsReady() ?? false
                    }
                });

                // Blocks until the connection is lost (or shutdown); the loop then reconnects.
                await ReadAsync();
            }
            catch (SocketException)
            {
                _log("Connection failed. Is GSPro running?", LogLevels.Info);
            }
            catch (Exception ex)
            {
                // Never spin: any unexpected failure is treated like a failed attempt and backed off.
                _log($"Unknown connection failure: {ex}", LogLevels.Warning);
            }
            finally
            {
                CleanupConnection();
            }

            if (_shuttingDown || (MaxRetries != -1 && attempt >= MaxRetries))
                break;

            _log($"Retrying in {RetryDelay / 1000} seconds.", LogLevels.Info);
            await Task.Delay(RetryDelay);
        }

        if (!_shuttingDown)
        {
            _log("Exceeded max connection attempts. Giving up.", LogLevels.Info);
            _log("Could not connect to GSPro. Shot data will not be sent.", LogLevels.Warning);
        }
    }

    public static Task Send(GsProRequest request)
    {
        return SendAsync(request);
    }

    private static async Task SendAsync(GsProRequest request)
    {
        if (request == null) return;

        TcpClient client;
        NetworkStream stream;
        lock (StateLock)
        {
            client = _client;
            stream = _stream;
        }

        if (stream == null || client == null || !client.Connected) return;

        var options = new JsonSerializerSettings
        {
            Formatting = Formatting.Indented,
            NullValueHandling = NullValueHandling.Ignore
        };

        var jsonRequest = JsonConvert.SerializeObject(request, options);
        var buffer = Encoding.UTF8.GetBytes(jsonRequest);

        // Serialize writes so a status update can't interleave with shot data on the wire.
        await SendLock.WaitAsync();
        try
        {
            _log($"\nSending request:\n{jsonRequest}", LogLevels.Debug);
            await stream.WriteAsync(buffer, 0, buffer.Length);
        }
        catch (Exception ex)
        {
            _log($"Failed to send request to GSPro:\n{ex}", LogLevels.Warning);
        }
        finally
        {
            SendLock.Release();
        }
    }

    private static async Task ReadAsync()
    {
        TcpClient client;
        NetworkStream stream;
        lock (StateLock)
        {
            client = _client;
            stream = _stream;
        }

        if (client == null || stream == null) return;

        while (!_shuttingDown && client.Connected)
        {
            var jsonResponse = string.Empty;
            using var memoryStream = new MemoryStream();
            try
            {
                var receiveBuffer = new byte[4096];
                int bytesRead;
                do
                {
                    bytesRead = await stream.ReadAsync(receiveBuffer, 0, receiveBuffer.Length);
                    if (bytesRead > 0) memoryStream.Write(receiveBuffer, 0, bytesRead);
                } while (stream.DataAvailable && bytesRead > 0);

                // Remote closed the connection cleanly.
                if (bytesRead == 0 && memoryStream.Length == 0)
                    break;

                jsonResponse = Encoding.UTF8.GetString(memoryStream.ToArray());
                _log($"\nResponse:\n{jsonResponse}", LogLevels.Debug);

                using var stringReader = new StringReader(jsonResponse);
                using var jsonReader = new JsonTextReader(stringReader) { SupportMultipleContent = true };
                var serializer = new JsonSerializer
                {
                    MissingMemberHandling = MissingMemberHandling.Ignore,
                    NullValueHandling = NullValueHandling.Ignore
                };

                var responses = new List<GsProResponse>();
                while (await jsonReader.ReadAsync())
                    try
                    {
                        var response = serializer.Deserialize<GsProResponse>(jsonReader);
                        if (response != null) responses.Add(response);
                    }
                    catch (Exception ex)
                    {
                        _log($"Couldn't deserialize because {ex}", LogLevels.Debug);
                    }

                foreach (var response in responses)
                    GsProApi.OnResponse(response);
            }
            /*
             * This exception occurs when GSPro's API returns two json objects back
             * in the same response. This seems to only occur when a match/hole starts
             * and the ready message is sent with an immediate "match ended" message,
             * which we can assume is a bug. Since that is the only example we see,
             * we can treat this scenario like a match/hole start message
             */
            catch (JsonException)
            {
                if (jsonResponse.Contains("GSPro ready"))
                    GsProApi.OnResponse(new GsProResponse
                    {
                        Code = 202,
                        Message = "GSPro ready"
                    });
            }
            catch (Exception ex) when (ex is IOException or SocketException or ObjectDisposedException)
            {
                break;
            }
            catch (Exception ex)
            {
                _log($"GSPro responded unexpectedly:\n{ex}", LogLevels.Warning);
            }
        }
    }

    private static void CleanupConnection()
    {
        lock (StateLock)
        {
            try
            {
                if (_client?.Client != null && _client.Client.Connected)
                    _client.Client.Shutdown(SocketShutdown.Both);
            }
            catch (Exception ex)
            {
                _log?.Invoke($"Couldn't gracefully close the socket connection. The server probably hung up.\n{ex}",
                    LogLevels.Debug);
            }

            try
            {
                _stream?.Dispose();
            }
            catch
            {
                // Ignore cleanup failures.
            }

            try
            {
                _client?.Dispose();
            }
            catch
            {
                // Ignore cleanup failures.
            }

            _stream = null;
            _client = null;
        }
    }

    private static void CurrentDomain_ProcessExit(object sender, EventArgs e)
    {
        _shuttingDown = true;
        _log?.Invoke("Shutting down.....", LogLevels.Info);
        CleanupConnection();
    }
}
