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

        // Preserve earlier sessions: roll the file over once it gets large, then
        // append so a crash or restart never erases the previous run's evidence.
        RollLogFile(fullPath);

        if (!Utility.TryOpenFileStream(fullPath, FileMode.Append, out var fileStream,
                share: FileShare.Read, access: FileAccess.Write))
        {
            Console.Error.WriteLine($"Could not open log file at {fullPath}; file logging is disabled.");
            LogWriter = TextWriter.Null;
            return;
        }

        LogWriter = TextWriter.Synchronized(new StreamWriter(fileStream, Utility.UTF8NoBom));

        try
        {
            var stamp = $"===== OpenSkyPlus session started {DateTime.Now:yyyy-MM-dd HH:mm:ss} =====";
            LogWriter.WriteLine(stamp);
            LogWriter.Flush();
        }
        catch (Exception ex)
        {
            Console.Error.WriteLine($"Failed to write session banner: {ex.Message}");
        }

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

    private const long MaxLogBytes = 8L * 1024 * 1024;

    /// <summary>
    /// Moves the current log file into a "logs" subfolder (timestamped) when it
    /// exceeds <see cref="MaxLogBytes"/>, so the active log never grows without
    /// bound and older sessions are retained for troubleshooting.
    /// </summary>
    private static void RollLogFile(string fullPath)
    {
        try
        {
            var directory = Path.GetDirectoryName(fullPath);
            if (string.IsNullOrEmpty(directory))
                return;

            Directory.CreateDirectory(directory);

            var info = new FileInfo(fullPath);
            if (!info.Exists || info.Length < MaxLogBytes)
                return;

            var archiveDirectory = Path.Combine(directory, "logs");
            Directory.CreateDirectory(archiveDirectory);

            var archived = Path.Combine(archiveDirectory, $"Log.{DateTime.Now:yyyyMMdd_HHmmss}.txt");
            if (File.Exists(archived))
                archived = Path.Combine(archiveDirectory, $"Log.{DateTime.Now:yyyyMMdd_HHmmss}.{Guid.NewGuid():N}.txt");

            File.Move(fullPath, archived);
        }
        catch (Exception ex)
        {
            Console.Error.WriteLine($"Failed to roll log file: {ex.Message}");
        }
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
