using System;
using System.Linq;
using System.Threading.Tasks;
using OpenSkyPlusApi;

namespace GSPro4OSP;

internal static class GsProApi
{
    private static Action<string, LogLevels> _log;
    private static GsPro4Osp _launchMonitorApi;
    public static bool InMatch { get; private set; }

    public static async Task Initialize(GsPro4Osp launchMonitorApi)
    {
        try
        {
            _log = GsPro4Osp.Logger;
            _launchMonitorApi = launchMonitorApi;
            ConnectionManager.MessageConnected += RespondToConnect;
            await ConnectionManager.Connect();
        }
        catch (Exception ex)
        {
            _log?.Invoke($"GSPro API initialization failed:\n{ex}", LogLevels.Warning);
        }
    }

    public static void OnResponse(GsProResponse response)
    {
        try
        {
            var responseCode = response?.Code ?? 0;

            switch (responseCode)
            {
                case 201:
                    if (!string.IsNullOrEmpty(response?.Player?.Handed))
                        CheckPlayerHandedness(response.Player.Handed);

                    // 201 carries player/game context; (re)arm the monitor for the next shot.
                    // DistanceToTarget can legitimately be 0 (e.g. a tap-in), so do not gate on it.
                    if (response?.Player != null)
                    {
                        CalculatePuttingMode(response.Player.Club, response.Player.DistanceToTarget ?? 0);
                        _launchMonitorApi.ReadyForNextShot();
                    }

                    break;
                case 202:
                    InMatch = true;
                    break;
                case 203:
                    if ((response?.Message ?? "") == "GSPro round ended")
                        InMatch = false;
                    break;
                default:
                    if ((response?.Code ?? 500) >= 500)
                        _log?.Invoke($"Received a failure response from GSPro:\nCode: {response?.Code}\n" +
                                     $"Message: {response?.Message}", LogLevels.Warning);
                    break;
            }
        }
        catch (Exception ex)
        {
            _log?.Invoke($"Failed when processing response:\n{ex}", LogLevels.Debug);
        }
    }

    private static void CheckPlayerHandedness(string handed)
    {
        switch (handed?.Trim().ToUpperInvariant())
        {
            case "RH":
                _launchMonitorApi.SetHandedness(Handedness.Right);
                break;
            case "LH":
                _launchMonitorApi.SetHandedness(Handedness.Left);
                break;
            default:
                _log?.Invoke($"Ignoring unknown handedness '{handed}' reported by GSPro.", LogLevels.Warning);
                break;
        }
    }

    private static void CalculatePuttingMode(string club, float distanceToPin)
    {
        try
        {
            var distanceToPtMode = ConfigurationManager.Configuration.DistanceToPtMode;
            var puttingModeClubs = ConfigurationManager.Configuration.PuttingModeClubs;
            var shotMode = _launchMonitorApi.GetShotMode();

            // Never switch automatically.
            if (distanceToPtMode < 0)
                return;

            bool wantPutting;
            if (distanceToPtMode == 0)
                // Switch based on club selection.
                wantPutting = puttingModeClubs?.Contains(club) == true;
            else
                // Switch based on distance to pin (or an explicit putter selection).
                wantPutting = club == "PT" || (distanceToPin != 0 && distanceToPin <= distanceToPtMode);

            if (wantPutting)
            {
                if (shotMode == ShotMode.Normal) _launchMonitorApi.SetPuttingMode();
            }
            else if (shotMode == ShotMode.Putting)
            {
                _launchMonitorApi.SetNormalMode();
            }
        }
        catch (Exception ex)
        {
            _log?.Invoke($"Calculate putting mode failed:\n{ex}", LogLevels.Debug);
        }
    }

    private static void RespondToConnect()
    {
        if (InMatch)
            _launchMonitorApi?.ReadyForNextShot();
    }

    public static async Task SendStatus(bool ready)
    {
        try
        {
            var request = new GsProRequest
            {
                ShotDataOptions = new ShotDataOptions
                {
                    IsHeartBeat = false,
                    LaunchMonitorIsReady = ready
                }
            };
            await ConnectionManager.Send(request);
        }
        catch (Exception ex)
        {
            _log?.Invoke($"Failed to send status to GSPro:\n{ex}", LogLevels.Debug);
        }
    }

    public static async Task SendShotData(ShotData shotData)
    {
        try
        {
            if (shotData == null)
            {
                _log?.Invoke("No shot data available to send to GSPro; skipping.", LogLevels.Warning);
                return;
            }

            var clubData = new ClubData();
            var ballData = new BallData();

            clubData.Speed = (shotData.Club?.HeadSpeed ?? 0f) * 2.23694f; // m/s to mph
            ballData.HLA = shotData.Launch?.HorizontalAngle ?? 0f;
            ballData.VLA = shotData.Launch?.LaunchAngle ?? 0f;
            ballData.Speed = (shotData.Launch?.TotalSpeed ?? 0f) * 2.23694f; // m/s to mph
            _log?.Invoke($"Adjusting shot speed from {shotData.Launch?.TotalSpeed}m/s to {ballData.Speed}mph",
                LogLevels.Debug);
            ballData.BackSpin = shotData.Spin?.Backspin ?? 0f;
            ballData.SideSpin = shotData.Spin?.SideSpin ?? 0f;
            ballData.TotalSpin = shotData.Spin?.TotalSpin ?? 0f;
            ballData.SpinAxis = shotData.Spin?.SpinAxis ?? 0f;

            var request = new GsProRequest
            {
                ShotNumber = ShotCounter.Shot,
                ClubData = clubData,
                BallData = ballData
            };
            request.ShotDataOptions.ContainsBallData = true;
            request.ShotDataOptions.ContainsClubData = true;
            request.ShotDataOptions.IsHeartBeat = false;

            await ConnectionManager.Send(request);
        }
        catch (Exception ex)
        {
            _log?.Invoke($"Failed to send shot data to GSPro:\n{ex}", LogLevels.Warning);
        }
    }
}

public class GsProResponse
{
    public int? Code { get; set; } = null;
    public string Message { get; set; } = null;
    public PlayerData Player { get; set; } = null;
}

public class PlayerData
{
    public string Handed { get; set; } = null;
    public string Club { get; set; } = null;
    public float? DistanceToTarget { get; set; } = null;
    public string Surface { get; set; } = null;
}

public class GsProRequest
{
    public string APIversion = "1";

    public GsProRequest()
    {
    }

    public string DeviceID { get; set; } = "GsPro4Osp";
    public string Units { get; set; } = "Yards";
    public int ShotNumber { get; set; } = ShotCounter.Shot;
    public BallData BallData { get; set; }
    public ClubData ClubData { get; set; }
    public ShotDataOptions ShotDataOptions { get; set; } = new();
}

public class BallData
{
    public float? Speed { get; set; }
    public float? SpinAxis { get; set; }
    public float? TotalSpin { get; set; }
    public float? BackSpin { get; set; } // required if TotalSpin missing
    public float? SideSpin { get; set; } // required if TotalSpin missing
    public float? HLA { get; set; }
    public float? VLA { get; set; }
    public float? CarryDistance { get; set; } = null; // optional
}

public class ClubData
{
    public float? Speed { get; set; }
    public float? AngleOfAttack { get; set; } = null;
    public float? FaceToTarget { get; set; } = null;
    public float? Lie { get; set; } = null;
    public float? Loft { get; set; } = null;
    public float? Path { get; set; } = null;
    public float? SpeedAtImpact { get; set; } = null;
    public float? VerticalFaceImpact { get; set; } = null;
    public float? HorizontalFaceImpact { get; set; } = null;
    public float? ClosureRate { get; set; } = null;
}

public class ShotDataOptions
{
    public bool ContainsBallData { get; set; } // required
    public bool ContainsClubData { get; set; } // required
    public bool? LaunchMonitorIsReady { get; set; }
    public bool? LaunchMonitorBallDetected { get; set; } = null;
    public bool? IsHeartBeat { get; set; } = true;
}
