using System;
using System.Collections.Generic;
using System.IO;
using System.Reflection;
using Microsoft.Extensions.Configuration;
using OpenSkyPlusApi;

namespace GSPro4OSP;

internal static class ConfigurationManager
{
    public static PluginSettings Configuration { get; }

    static ConfigurationManager()
    {
        var whereAmI = Path.GetDirectoryName(Assembly.GetExecutingAssembly().Location) ?? string.Empty;

        Configuration = new PluginSettings();
        try
        {
            new ConfigurationBuilder()
                .SetBasePath(whereAmI)
                .AddJsonFile("pluginsettings.json", optional: true, reloadOnChange: false)
                .Build()
                .GetSection("PluginSettings")
                .Bind(Configuration);
        }
        catch (Exception ex)
        {
            GsPro4Osp.Logger($"Failed to load pluginsettings.json; using built-in defaults.\n{ex}", LogLevels.Warning);
        }
    }
}

public class PluginSettings
{
    public string Hostname { get; set; }
    public int Port { get; set; }
    public int MaxRetries { get; set; } // -1 = forever
    public int RetryDelay { get; set; } // in ms

    // Distance in yards for the monitor to switch to putting mode.
    // < 0: never switch (except when the putter is explicitly selected)
    //   0: switch based on club selection
    //  >0: switch based on distance to pin or putter club
    public float DistanceToPtMode { get; set; }

    /// <summary>
    ///     When switching based on clubs, this list is used to switch to Putting mode.
    /// </summary>
    public string[] PuttingModeClubs { get; set; }

    /// <summary>
    ///     The SkyTrak STSW feed only carries measured club head speed; everything else (path, face,
    ///     loft, lie) has to be derived. When true (default), GSPro4OSP estimates those from
    ///     ball flight and the club selected in GSPro, mirroring the "calculated" club data that the
    ///     Rela app shows for SkyTrak. Set to false to send only the measured head speed.
    /// </summary>
    public bool EstimateClubData { get; set; } = true;

    /// <summary>
    ///     Optional club head specs used for the loft/lie estimate and the ball-flight math, keyed by
    ///     GSPro club code, e.g. "7I": [34, 62.5] (loft&deg;, lie&deg;). Entries override the built-in defaults.
    /// </summary>
    public Dictionary<string, float[]> ClubSpecs { get; set; }

    /// <summary>
    ///     Optional path of a CSV file that every forwarded shot is appended to (measured ball data
    ///     plus the estimated club metrics). Used to calibrate the estimation constants, e.g. against
    ///     the numbers the Rela app shows for the same shots. Empty (default) disables it.
    /// </summary>
    public string ShotLogFile { get; set; } = "";
}
