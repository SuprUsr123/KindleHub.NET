using System;
using System.Collections.ObjectModel;
using System.Linq;
using Avalonia.Media;
using KindleHub.Client.Diagnostics;

namespace KindleHub.Client.ViewModels;

/// <summary>One console row, pre-formatted for the list so no value
/// converters are needed and 2000 rows stay cheap to render.</summary>
public class DebugLogRow
{
    private static readonly IBrush TraceBrush = new SolidColorBrush(Color.Parse("#9E9E9E"));
    private static readonly IBrush DebugBrush = new SolidColorBrush(Color.Parse("#7AA2F7"));
    private static readonly IBrush InfoBrush = new SolidColorBrush(Color.Parse("#4CAF50"));
    private static readonly IBrush WarningBrush = new SolidColorBrush(Color.Parse("#E6A23C"));
    private static readonly IBrush ErrorBrush = new SolidColorBrush(Color.Parse("#E5484D"));

    public DebugLogRow(DebugLogEntry entry)
    {
        Time = entry.Timestamp.LocalDateTime.ToString("HH:mm:ss.fff");
        Level = entry.Level;
        Category = entry.Category;
        Message = entry.Message;
    }

    public string Time { get; }
    public DebugLogLevel Level { get; }
    public string LevelText => Level.ToString().ToUpperInvariant();
    public string Category { get; }
    public string Message { get; }
    public IBrush LevelBrush => Level switch
    {
        DebugLogLevel.Trace => TraceBrush,
        DebugLogLevel.Debug => DebugBrush,
        DebugLogLevel.Info => InfoBrush,
        DebugLogLevel.Warning => WarningBrush,
        _ => ErrorBrush
    };
}

/// <summary>
/// The live log behind the debug console (F12). Everything the app logs —
/// API traffic, poll failures, clipboard refusals, unhandled exceptions —
/// arrives here through <see cref="DebugLog"/>; this view model filters it
/// by level and text and hands it to the window.
/// </summary>
public class DebugConsoleViewModel : ViewModelBase, IDisposable
{
    /// <summary>Filter choices: index doubles as the minimum level shown.</summary>
    public static readonly string[] LevelChoices = { "All levels", "Debug and up", "Info and up", "Warnings and errors", "Errors only" };

    private int _levelIndex;
    private string _filterText = "";
    private bool _followTail = true;
    private string _statusText = "The console shows live diagnostics as they happen.";
    private string _headerText = "";
    private bool _disposed;

    public DebugConsoleViewModel()
    {
        SaveCommand = new RelayCommand(SaveToDisk);
        ClearCommand = new RelayCommand(Clear);
        Rebuild();
        DebugLog.EntryAdded += OnEntryAdded;
    }

    public ObservableCollection<DebugLogRow> Rows { get; } = new();

    /// <summary>Raised when a row was appended while follow-tail is on, so the
    /// window keeps the newest row visible.</summary>
    public event EventHandler? FollowTailRequested;

    public RelayCommand SaveCommand { get; }
    public RelayCommand ClearCommand { get; }

    public string[] Choices => LevelChoices;

    public int LevelIndex
    {
        get => _levelIndex;
        set { if (SetProperty(ref _levelIndex, value)) Rebuild(); }
    }

    public string FilterText
    {
        get => _filterText;
        set { if (SetProperty(ref _filterText, value)) Rebuild(); }
    }

    public bool FollowTail
    {
        get => _followTail;
        set => SetProperty(ref _followTail, value);
    }

    public string StatusText { get => _statusText; set => SetProperty(ref _statusText, value); }
    public string HeaderText { get => _headerText; private set => SetProperty(ref _headerText, value); }

    private void OnEntryAdded(DebugLogEntry entry)
    {
        if (_disposed) return;
        var row = new DebugLogRow(entry);
        if (Passes(row))
        {
            Rows.Add(row);
            if (FollowTail) FollowTailRequested?.Invoke(this, EventArgs.Empty);
        }
        RefreshHeaderText();
    }

    private bool Passes(DebugLogRow row)
    {
        if ((int)row.Level < _levelIndex) return false;
        var query = _filterText?.Trim();
        if (string.IsNullOrEmpty(query)) return true;
        return row.Category.Contains(query, StringComparison.OrdinalIgnoreCase)
               || row.Message.Contains(query, StringComparison.OrdinalIgnoreCase)
               || row.Time.Contains(query, StringComparison.OrdinalIgnoreCase);
    }

    /// <summary>Rebuild the visible rows from the ring after the level or
    /// text filter changes (and on first show).</summary>
    private void Rebuild()
    {
        Rows.Clear();
        foreach (var entry in DebugLog.Snapshot())
        {
            var row = new DebugLogRow(entry);
            if (Passes(row)) Rows.Add(row);
        }
        RefreshHeaderText();
        FollowTailRequested?.Invoke(this, EventArgs.Empty);
    }

    private void RefreshHeaderText()
    {
        var errors = DebugLog.ErrorCount;
        var warnings = DebugLog.WarningCount;
        HeaderText = $"{DebugLog.Count:N0} entries buffered · {errors} error{(errors == 1 ? "" : "s")} · {warnings} warning{(warnings == 1 ? "" : "s")} · showing {Rows.Count:N0}";
    }

    /// <summary>Copy the FULL buffer (not just filtered rows), so a bug
    /// report never depends on what a filter happened to hide. The window
    /// owns the clipboard, so it asks this for the text.</summary>
    public string CopyAllText() => DebugLog.FormatAll();

    public void SaveToDisk()
    {
        var path = DebugLog.SaveToDisk();
        StatusText = path == null ? "Couldn't save the log file." : "Saved " + path;
    }

    public void Clear()
    {
        DebugLog.Clear();
        Rows.Clear();
        StatusText = "Log cleared.";
        RefreshHeaderText();
    }

    public void Dispose()
    {
        if (_disposed) return;
        _disposed = true;
        DebugLog.EntryAdded -= OnEntryAdded;
        GC.SuppressFinalize(this);
    }
}
