using System;
using System.Collections.Generic;
using System.IO;
using System.Text;
using Avalonia.Threading;

namespace KindleHub.Client.Diagnostics;

/// <summary>Severity of a diagnostics entry. Ordered so a "minimum level"
/// filter is a plain `&gt;=` compare.</summary>
public enum DebugLogLevel { Trace = 0, Debug = 1, Info = 2, Warning = 3, Error = 4 }

/// <summary>One diagnostics row: when it happened, how loud it was, which
/// subsystem wrote it, and what it says.</summary>
public readonly record struct DebugLogEntry(DateTimeOffset Timestamp, DebugLogLevel Level, string Category, string Message);

/// <summary>
/// In-app diagnostics sink. The client is normally launched from a file
/// manager, so `Console.WriteLine` and trace logs go nowhere a user can see;
/// this keeps a bounded in-memory ring of everything that happened, which the
/// debug console (F12) shows live and `Save to disk` / `Copy all` hand to
/// whoever is chasing a bug. Everything is thread-safe — API replies and poll
/// loops log from worker threads.
/// </summary>
public static class DebugLog
{
    /// <summary>How many entries are kept. Old entries fall off the front;
    /// a runaway log loop can't grow without bound.</summary>
    public const int Capacity = 2000;

    private static readonly object Gate = new();
    private static readonly Queue<DebugLogEntry> Entries = new();
    private static int _errorCount;
    private static int _warningCount;
    private static DateTimeOffset _startedAt = DateTimeOffset.UtcNow;

    /// <summary>Raised after each entry is appended. Always delivered on the
    /// UI thread when Avalonia is running, so listeners can touch controls.
    /// </summary>
    public static event Action<DebugLogEntry>? EntryAdded;

    /// <summary>Set by the host when launched with `-debug`: every entry is
    /// also echoed to stdout in addition to the console window. Warnings and
    /// errors are echoed regardless, for the terminal-launched case.</summary>
    public static bool EchoToConsole;

    public static int Count { get { lock (Gate) return Entries.Count; } }
    public static int ErrorCount { get { lock (Gate) return _errorCount; } }
    public static int WarningCount { get { lock (Gate) return _warningCount; } }
    public static DateTimeOffset StartedAt { get { lock (Gate) return _startedAt; } }

    /// <summary>Where saved diagnostics files land.</summary>
    public static string LogsFolder => Path.Combine(
        Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "KindleHubPro", "logs");

    public static void Trace(string category, string message) => Log(DebugLogLevel.Trace, category, message);
    public static void Debug(string category, string message) => Log(DebugLogLevel.Debug, category, message);
    public static void Info(string category, string message) => Log(DebugLogLevel.Info, category, message);
    public static void Warn(string category, string message) => Log(DebugLogLevel.Warning, category, message);
    public static void Error(string category, string message) => Log(DebugLogLevel.Error, category, message);

    /// <summary>Append an entry. Oldest entries fall off past
    /// <see cref="Capacity"/>; the tallies stay consistent with what a
    /// snapshot would contain.</summary>
    public static void Log(DebugLogLevel level, string category, string message)
    {
        var entry = new DebugLogEntry(DateTimeOffset.UtcNow, level, category ?? "", message ?? "");
        Action<DebugLogEntry>? toRaise;
        lock (Gate)
        {
            Entries.Enqueue(entry);
            while (Entries.Count > Capacity)
            {
                var dropped = Entries.Dequeue();
                if (dropped.Level == DebugLogLevel.Error) _errorCount--;
                if (dropped.Level == DebugLogLevel.Warning) _warningCount--;
            }
            if (level == DebugLogLevel.Error) _errorCount++;
            if (level == DebugLogLevel.Warning) _warningCount++;
            toRaise = EntryAdded;
        }

        if (EchoToConsole || level >= DebugLogLevel.Warning)
        {
            try { Console.Out.WriteLine(FormatLine(entry)); } catch { }
        }
        RaiseEntryAdded(toRaise, entry);
    }

    /// <summary>Everything currently in the ring, oldest first.</summary>
    public static IReadOnlyList<DebugLogEntry> Snapshot()
    {
        lock (Gate) return Entries.ToArray();
    }

    /// <summary>Drop every entry and reset the session tallies.</summary>
    public static void Clear()
    {
        lock (Gate)
        {
            Entries.Clear();
            _errorCount = 0;
            _warningCount = 0;
            _startedAt = DateTimeOffset.UtcNow;
        }
    }

    /// <summary>All entries as text, one per line, oldest first — what
    /// "Copy all" puts on the clipboard.</summary>
    public static string FormatAll()
    {
        var sb = new StringBuilder();
        foreach (var entry in Snapshot()) sb.AppendLine(FormatLine(entry));
        return sb.ToString();
    }

    /// <summary>Write the current ring to a timestamped file under
    /// <see cref="LogsFolder"/> and return its path (null when the disk
    /// refuses).</summary>
    public static string? SaveToDisk()
    {
        try
        {
            Directory.CreateDirectory(LogsFolder);
            var path = Path.Combine(LogsFolder, $"kindlehub-{DateTime.Now:yyyyMMdd-HHmmss}.log");
            File.WriteAllText(path, FormatAll());
            Info("diag", "Saved the diagnostics log to " + path);
            return path;
        }
        catch (Exception ex)
        {
            Error("diag", "Couldn't save the diagnostics log: " + ex.Message);
            return null;
        }
    }

    /// <summary>One-block bug report: build info, environment, and the
    /// session's error/warning tallies, without the full transcript.</summary>
    public static string DiagnosticsSummary()
    {
        var version = typeof(DebugLog).Assembly.GetName().Version?.ToString(3) ?? "?";
        var sb = new StringBuilder();
        sb.Append("KindleHub Pro diagnostics — ").AppendLine(DateTimeOffset.UtcNow.ToString("u"));
        sb.Append("Version: ").AppendLine(version);
        sb.Append("Runtime: ").Append(System.Runtime.InteropServices.RuntimeInformation.FrameworkDescription)
          .Append(" on ").AppendLine(System.Runtime.InteropServices.RuntimeInformation.OSDescription);
        sb.Append("Debug mode: ").AppendLine(EchoToConsole ? "on" : "off");
        var uptime = DateTimeOffset.UtcNow - StartedAt;
        sb.Append("Session uptime: ").AppendLine(uptime.ToString(@"d\.hh\:mm\:ss"));
        lock (Gate)
        {
            sb.Append("Session log: ").Append(Entries.Count).Append(" entries (")
              .Append(_errorCount).Append(" error").Append(_errorCount == 1 ? "" : "s")
              .Append(", ").Append(_warningCount).Append(" warning").Append(_warningCount == 1 ? "" : "s")
              .AppendLine(")");
        }
        sb.Append("Data directory: ").AppendLine(Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData));
        return sb.ToString();
    }

    /// <summary>Mark the start of a session in the log so saved files begin
    /// with where/when they came from.</summary>
    public static void SessionStart()
    {
        var version = typeof(DebugLog).Assembly.GetName().Version?.ToString(3) ?? "?";
        Info("diag", $"KindleHub Pro {version} starting — " +
                     System.Runtime.InteropServices.RuntimeInformation.FrameworkDescription +
                     " on " + System.Runtime.InteropServices.RuntimeInformation.OSDescription +
                     (EchoToConsole ? " (debug mode)" : "") + ".");
    }

    private static void RaiseEntryAdded(Action<DebugLogEntry>? handlers, DebugLogEntry entry)
    {
        if (handlers == null) return;
        try
        {
            var dispatcher = Dispatcher.UIThread;
            if (dispatcher != null && !dispatcher.CheckAccess())
            {
                dispatcher.Post(() => handlers?.Invoke(entry), DispatcherPriority.Background);
                return;
            }
        }
        catch { /* no dispatcher — deliver inline */ }
        try { handlers.Invoke(entry); } catch { }
    }

    private static string FormatLine(DebugLogEntry entry)
        => $"{entry.Timestamp.LocalDateTime:HH:mm:ss.fff} [{entry.Level.ToString().ToUpperInvariant()}] {entry.Category}: {entry.Message}";
}
