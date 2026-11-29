using System;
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
}
