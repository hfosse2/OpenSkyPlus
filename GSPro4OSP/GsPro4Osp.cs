using System;
using System.Threading;
using OpenSkyPlusApi;

namespace GSPro4OSP;

public static class ShotCounter
{
    private static int _shot;

    public static int Shot => Volatile.Read(ref _shot);

    public static void IncShot()
    {
        Interlocked.Increment(ref _shot);
    }

    public static void Reset()
    {
        Interlocked.Exchange(ref _shot, 0);
    }
}

public class GsPro4Osp : AbstractOpenSkyPlusApi
{
    public const string Name = "GsPro4Osp";
    public static GsPro4Osp Instance;

    protected override void Initialize()
    {
        Instance = this;
        PluginName = Name;

        ConnectionManager.Initialize();
        _ = GsProApi.Initialize(this);

        OnShot += HandleShot;
        OnReady += () => { HandleStatus(null, true); };
        OnNotReady += () => { HandleStatus(null, false); };
        OnConnect += () => { HandleStatus(true); };
        OnDisconnect += () => { HandleStatus(false); };
    }

    public static void Logger(string message, LogLevels level)
    {
        Instance?.LogToOpenSkyPlus($"{Name}> {message}", level);
    }

    public void HandleStatus(bool? connected = null, bool? ready = null)
    {
        try
        {
            var isConnected = connected ?? IsConnected();
            var isReady = ready ?? IsReady();

            _ = GsProApi.SendStatus(isConnected && isReady);
        }
        catch (Exception ex)
        {
            Logger($"Problem with setting ready/connected state\n{ex}", LogLevels.Warning);
        }
    }

    public static void HandleShot()
    {
        try
        {
            ShotCounter.IncShot();

            if (Instance == null)
            {
                Logger("Shot received before the plugin finished initializing; ignoring.", LogLevels.Warning);
                return;
            }

            _ = GsProApi.SendShotData(Instance.GetLastShot());
        }
        catch (Exception ex)
        {
            Logger($"Failed to process the incoming Shot from the monitor:\n{ex}", LogLevels.Warning);
        }
    }
}
