using System;
using System.IO;
using System.Threading;
using BepInEx;
using BepInEx.Logging;

namespace OpenSkyPlus;

public class OpenSkyPlusLogListener : ILogListener
{
    public OpenSkyPlusLogListener(string localPath, LogLevel logLevel = LogLevel.Info)
    {
        LogLevel = logLevel;

        var fullPath = Path.IsPathRooted(localPath)
            ? localPath
            : Path.Combine(Paths.BepInExRootPath, localPath);

        if (!Utility.TryOpenFileStream(fullPath, FileMode.Create, out var fileStream,
                share: FileShare.Read, access: FileAccess.Write))
        {
            Console.Error.WriteLine($"Could not open log file at {fullPath}; file logging is disabled.");
            LogWriter = TextWriter.Null;
            return;
        }

        LogWriter = TextWriter.Synchronized(new StreamWriter(fileStream, Utility.UTF8NoBom));
        FlushTimer = new Timer(_ =>
        {
            try
            {
                LogWriter?.Flush();
            }
            catch (Exception ex)
            {
                Console.Error.WriteLine($"Failed to flush log file: {ex.Message}");
            }
        }, null, 2000, 2000);
    }

    public LogLevel LogLevel { get; set; }
    public TextWriter LogWriter { get; protected set; }
    public Timer FlushTimer { get; protected set; }

    public void LogEvent(object sender, LogEventArgs eventArgs)
    {
        if (eventArgs.Source.SourceName != PluginInfo.PLUGIN_GUID || LogLevel < eventArgs.Level)
            return;

        var line = FormatLogLine(eventArgs);

        try
        {
            OpenSkyPlusUi.LogToConsole(line);
        }
        catch (Exception ex)
        {
            Console.Error.WriteLine($"Failed to write to the UI console: {ex.Message}");
        }

        try
        {
            LogWriter?.WriteLine(line);
        }
        catch (Exception ex)
        {
            Console.Error.WriteLine($"Failed to write to the log file: {ex.Message}");
        }
    }

    public void Dispose()
    {
        GC.SuppressFinalize(this);

        try
        {
            FlushTimer?.Dispose();
        }
        catch
        {
            // ignore
        }

        try
        {
            LogWriter?.Flush();
        }
        catch
        {
            // ignore
        }

        try
        {
            LogWriter?.Dispose();
        }
        catch
        {
            // ignore
        }
    }

    private string FormatLogLine(LogEventArgs logEventArgs)
    {
        return
            $"[{DateTime.Now.ToString("yyyy-MM-dd HH:mm:ss.fff")} | {logEventArgs.Level,-10}:{logEventArgs.Source.SourceName,20}] {logEventArgs.Data}";
    }

    ~OpenSkyPlusLogListener()
    {
        Dispose();
    }
}
