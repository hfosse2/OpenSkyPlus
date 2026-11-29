using System;
using System.IO;
using BepInEx.Logging;

namespace OpenSkyPlus;

public static class OpenSkyPlusLoggerInitializer
{
    private static ManualLogSource _logger;
    private static OpenSkyPlusLogListener _listener;

    public static void Initialize(ManualLogSource log)
    {
        _logger = log;

        var loggingPath = Path.Combine(OpenSkyPlusConfiguration.Config.AppSettings.LogPath, "Log.txt");

        var logLevel = Enum.TryParse<LogLevel>(OpenSkyPlusConfiguration.Config.AppSettings.LogLevel, true, out var level)
            ? level
            : LogLevel.Info;

        _logger.LogInfo($"Logging at: {loggingPath}");

        // Avoid stacking listeners (and leaking file handles) on repeated initialization.
        Shutdown();
        _listener = new OpenSkyPlusLogListener(loggingPath, logLevel);
        Logger.Listeners.Add(_listener);
    }

    public static void Shutdown()
    {
        if (_listener == null) return;

        Logger.Listeners.Remove(_listener);
        _listener.Dispose();
        _listener = null;
    }
}