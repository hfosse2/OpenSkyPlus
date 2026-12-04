using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Threading.Tasks;
using OpenSkyPlusApi;

namespace GSPro4OSP;

internal static class GsProApi
{
    private static Action<string, LogLevels> _log;
    private static GsPro4Osp _launchMonitorApi;
    private static string _lastClub = "";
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
                        if (!string.IsNullOrEmpty(response.Player.Club))
                            _lastClub = response.Player.Club.Trim().ToUpperInvariant();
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

            var headSpeedMph = (shotData.Club?.HeadSpeed ?? 0f) * 2.23694f; // m/s to mph

            clubData.Speed = headSpeedMph;
            ballData.HLA = shotData.Launch?.HorizontalAngle ?? 0f;
            ballData.VLA = shotData.Launch?.LaunchAngle ?? 0f;
            ballData.Speed = (shotData.Launch?.TotalSpeed ?? 0f) * 2.23694f; // m/s to mph
            _log?.Invoke($"Adjusting shot speed from {shotData.Launch?.TotalSpeed}m/s to {ballData.Speed}mph",
                LogLevels.Debug);
            ballData.BackSpin = shotData.Spin?.Backspin ?? 0f;
            ballData.SideSpin = shotData.Spin?.SideSpin ?? 0f;
            ballData.TotalSpin = shotData.Spin?.TotalSpin ?? 0f;
            ballData.SpinAxis = shotData.Spin?.SpinAxis ?? 0f;

            // The SkyTrak STSW feed only measures club head speed. Like the Rela app, derive the rest
            // of the club metrics from ball flight and the club GSPro reports as selected, so that
            // GSPro has club data to display instead of blanks.
            var hasMeasuredClubData = headSpeedMph > 0f && _lastClub != "PT";
            if (hasMeasuredClubData)
                clubData.SpeedAtImpact = headSpeedMph; // radar-based club speed is measured at impact

            if (hasMeasuredClubData && ConfigurationManager.Configuration.EstimateClubData)
                EstimateClubMetrics(clubData, ballData);

            LogShotCsv(ShotCounter.Shot, _lastClub, clubData, ballData);

            var request = new GsProRequest
            {
                ShotNumber = ShotCounter.Shot,
                ClubData = clubData,
                BallData = ballData
            };
            request.ShotDataOptions.ContainsBallData = true;
            request.ShotDataOptions.ContainsClubData = hasMeasuredClubData;
            request.ShotDataOptions.IsHeartBeat = false;

            await ConnectionManager.Send(request);
        }
        catch (Exception ex)
        {
            _log?.Invoke($"Failed to send shot data to GSPro:\n{ex}", LogLevels.Warning);
        }
    }

    /// <summary>
    ///     Derives loft/lie (from the GSPro-selected club's specs), face/path (from ball flight) and
    ///     vertical face impact (from the gear-effect backspin deficit) so GSPro's club data panel is
    ///     populated for monitors that, like the classic SkyTrak, only measure club head speed.
    ///     These are approximations of the same "calculated" club metrics the Rela app sends; fields
    ///     that cannot be derived from ball flight (attack angle, closure rate, horizontal impact)
    ///     are left unset.
    /// </summary>
    private static void EstimateClubMetrics(ClubData clubData, BallData ballData)
    {
        var hla = ballData.HLA ?? 0f;
        var backspin = ballData.BackSpin ?? 0f;
        var sidespin = ballData.SideSpin ?? 0f;

        float loft = 0f, lie = 0f;
        var hasSpecs = TryGetClubSpecs(_lastClub, out loft, out lie);
        if (hasSpecs)
        {
            clubData.Loft = loft;
            clubData.Lie = lie;
        }

        // Only worth deriving face/path when there is meaningful spin to work from.
        if (backspin * backspin + sidespin * sidespin < 10000f)
            return;

        // Spin axis tilt off the pure backspin plane: tan(tilt) = sidespin / backspin.
        var tilt = (float)(Math.Atan2(sidespin, Math.Abs(backspin)) * 180.0 / Math.PI);

        // Spin loft ratio grows with club loft (~2.4 for a driver, ~4.5+ for a wedge).
        var spr = hasSpecs ? Clamp(2.4f + (loft - 10f) * 0.06f, 2.0f, 5.5f) : 3.0f;

        // Face-to-path is the tilt compressed by the spin loft ratio; the ball's start
        // direction (HLA) is very close to face-to-target; path follows from both.
        var faceToPath = Clamp((float)(Math.Atan(Math.Tan(tilt * Math.PI / 180.0) / spr) * 180.0 / Math.PI), -10f, 10f);
        var faceToTarget = Clamp(hla / 0.9f, -15f, 15f);
        clubData.FaceToTarget = faceToTarget;
        clubData.Path = Clamp(faceToTarget - faceToPath, -15f, 15f);

        // Vertical face impact via the gear effect: strikes below center add backspin, strikes above
        // center remove it, relative to what the club's loft and the ball speed should produce.
        if (hasSpecs && backspin > 200f && ballData.Speed is > 0f)
        {
            var deficit = ExpectedBackspin(loft, ballData.Speed.Value) - backspin;
            clubData.VerticalFaceImpact = Clamp(deficit * 0.008f, -15f, 15f); // ~mm from center, + = high
        }

        // Attack angle, closure rate and horizontal face impact cannot be derived from ball-only
        // data (the sidespin signal is already used for face/path), so they stay unset.

        _log?.Invoke(
            $"Estimated club data for {_lastClub}: loft={clubData.Loft?.ToString() ?? "-"}, " +
            $"lie={clubData.Lie?.ToString() ?? "-"}, path={clubData.Path}, " +
            $"faceToTarget={clubData.FaceToTarget}, vertImpact={clubData.VerticalFaceImpact?.ToString() ?? "-"}",
            LogLevels.Debug);
    }

    /// <summary>
    ///     Typical centered-strike backspin (rpm) per mph of ball speed for a given loft; interpolated
    ///     from measured norms (driver ~17 rpm/mph at 10 deg, 7-iron ~65 at 34 deg, wedge ~125 at 50 deg).
    /// </summary>
    private static float ExpectedBackspin(float loft, float ballSpeedMph)
    {
        float[][] norms =
        [
            [10f, 17f], [20f, 40f], [30f, 62f], [40f, 90f], [50f, 120f], [58f, 140f]
        ];

        var rpmPerMph = norms[0][1];
        if (loft <= norms[0][0])
            rpmPerMph = norms[0][1];
        else if (loft >= norms[norms.Length - 1][0])
            rpmPerMph = norms[norms.Length - 1][1];
        else
            for (var i = 1; i < norms.Length; i++)
                if (loft <= norms[i][0])
                {
                    var (l0, r0) = (norms[i - 1][0], norms[i - 1][1]);
                    var (l1, r1) = (norms[i][0], norms[i][1]);
                    rpmPerMph = r0 + (loft - l0) * (r1 - r0) / (l1 - l0);
                    break;
                }

        return rpmPerMph * ballSpeedMph;
    }

    private static bool TryGetClubSpecs(string clubCode, out float loft, out float lie)
    {
        loft = 0f;
        lie = 0f;
        if (string.IsNullOrEmpty(clubCode))
            return false;

        var specs = ConfigurationManager.Configuration.ClubSpecs;
        if (specs != null && specs.TryGetValue(clubCode, out var overrideSpecs) &&
            overrideSpecs != null && overrideSpecs.Length >= 2)
        {
            loft = overrideSpecs[0];
            lie = overrideSpecs[1];
            return true;
        }

        if (!DefaultClubSpecs.TryGetValue(clubCode, out var defaults))
            return false;

        loft = defaults.Loft;
        lie = defaults.Lie;
        return true;
    }

    private static float Clamp(float value, float min, float max) =>
        value < min ? min : value > max ? max : value;

    /// <summary>
    ///     Appends every forwarded shot to the CSV configured by ShotLogFile (no-op when unset):
    ///     measured ball data and the estimated club metrics, so the estimation constants can be
    ///     calibrated from recorded sessions, e.g. against the Rela app's numbers for the same shots.
    /// </summary>
    private static void LogShotCsv(int shotNumber, string club, ClubData clubData, BallData ballData)
    {
        var path = ConfigurationManager.Configuration.ShotLogFile;
        if (string.IsNullOrWhiteSpace(path))
            return;

        try
        {
            var fullPath = Path.GetFullPath(path);
            var directory = Path.GetDirectoryName(fullPath);
            if (!string.IsNullOrEmpty(directory))
                Directory.CreateDirectory(directory);

            var isNew = !File.Exists(fullPath);
            using var writer = new StreamWriter(fullPath, true);
            if (isNew)
                writer.WriteLine("time,shot,club,head_mph,ball_mph,vla,hla,back_spin,side_spin,total_spin," +
                                 "spin_axis,loft,lie,face_to_target,path,vert_impact");

            writer.WriteLine(string.Join(",",
                DateTime.Now.ToString("s", CultureInfo.InvariantCulture),
                shotNumber.ToString(CultureInfo.InvariantCulture),
                club,
                FmtCsv(clubData.Speed), FmtCsv(ballData.Speed),
                FmtCsv(ballData.VLA), FmtCsv(ballData.HLA),
                FmtCsv(ballData.BackSpin), FmtCsv(ballData.SideSpin),
                FmtCsv(ballData.TotalSpin), FmtCsv(ballData.SpinAxis),
                FmtCsv(clubData.Loft), FmtCsv(clubData.Lie),
                FmtCsv(clubData.FaceToTarget), FmtCsv(clubData.Path), FmtCsv(clubData.VerticalFaceImpact)));
        }
        catch (Exception ex)
        {
            _log?.Invoke($"Failed to append shot to ShotLogFile '{path}':\n{ex}", LogLevels.Debug);
        }
    }

    private static string FmtCsv(float? value) =>
        value?.ToString("0.##", CultureInfo.InvariantCulture) ?? "";

    // Typical modern set specifications ([loft, lie] in degrees); GSPro club codes.
    private static readonly Dictionary<string, (float Loft, float Lie)> DefaultClubSpecs = new()
    {
        ["DR"] = (10.5f, 56.5f),
        ["1W"] = (10.5f, 56.5f),
        ["2W"] = (12.5f, 56.5f),
        ["3W"] = (15.0f, 56.0f),
        ["4W"] = (17.0f, 56.5f),
        ["5W"] = (18.0f, 56.5f),
        ["6W"] = (20.0f, 57.0f),
        ["7W"] = (21.0f, 57.5f),
        ["8W"] = (23.0f, 58.0f),
        ["9W"] = (24.0f, 58.0f),
        ["3H"] = (21.0f, 58.5f),
        ["4H"] = (24.0f, 59.5f),
        ["5H"] = (27.0f, 60.0f),
        ["2I"] = (18.0f, 59.0f),
        ["3I"] = (21.0f, 59.5f),
        ["4I"] = (24.0f, 60.5f),
        ["5I"] = (27.0f, 61.0f),
        ["6I"] = (30.0f, 61.5f),
        ["7I"] = (34.0f, 62.5f),
        ["8I"] = (38.0f, 63.0f),
        ["9I"] = (42.0f, 63.5f),
        ["PW"] = (45.0f, 63.5f),
        ["GW"] = (50.0f, 64.0f),
        ["AW"] = (50.0f, 64.0f),
        ["SW"] = (55.0f, 64.0f),
        ["LW"] = (58.0f, 64.0f),
        ["PT"] = (3.5f, 70.0f)
    };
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
