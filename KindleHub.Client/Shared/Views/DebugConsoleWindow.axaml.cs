using System;
using System.Linq;
using Avalonia.Controls;
using Avalonia.Input.Platform;
using Avalonia.Interactivity;
using Avalonia.Threading;
using Avalonia.VisualTree;
using KindleHub.Client.Diagnostics;
using KindleHub.Client.ViewModels;

namespace KindleHub.Client.Views;

/// <summary>
/// The F12 debug console: a live view of everything the app logs. One
/// instance at a time; <see cref="Toggle"/> flips it, so the shortcut feels
/// like the browser consoles it imitates.
/// </summary>
public partial class DebugConsoleWindow : Window
{
    private static DebugConsoleWindow? _instance;
    private readonly DebugConsoleViewModel _viewModel = new();
    private ScrollViewer? _scroller;

    public DebugConsoleWindow()
    {
        InitializeComponent();
        DataContext = _viewModel;
        _viewModel.FollowTailRequested += OnFollowTail;
        Opened += (_, _) =>
        {
            // The ListBox template owns its scroller; grab it once so
            // follow-tail jumps do not walk the visual tree every entry.
            _scroller = LogList.GetVisualDescendants().OfType<ScrollViewer>().FirstOrDefault();
            ScrollToTail();
        };
        Closed += (_, _) =>
        {
            _viewModel.FollowTailRequested -= OnFollowTail;
            _viewModel.Dispose();
            if (_instance == this) _instance = null;
        };
    }

    /// <summary>F12 behaviour: open when closed, close when open.</summary>
    public static void Toggle()
    {
        if (_instance != null)
        {
            _instance.Close();
            return;
        }
        _instance = new DebugConsoleWindow();
        _instance.Show();
        DebugLog.Debug("diag", "Debug console opened.");
    }

    /// <summary>Open (or bring to front) — used by Settings and `-debug`.</summary>
    public static void ShowOrActivate()
    {
        if (_instance != null)
        {
            _instance.Activate();
            return;
        }
        _instance = new DebugConsoleWindow();
        _instance.Show();
    }

    private void OnFollowTail(object? sender, EventArgs e)
    {
        if (Dispatcher.UIThread.CheckAccess()) ScrollToTail();
        else Dispatcher.UIThread.Post(ScrollToTail, DispatcherPriority.Render);
    }

    private void ScrollToTail()
    {
        if (_scroller != null) _scroller.ScrollToEnd();
    }

    /// <summary>Put the whole buffer on the clipboard — the full log, not the
    /// filtered view, so nothing a filter hid goes missing from a report.</summary>
    private async void CopyAll_Click(object? sender, RoutedEventArgs e)
    {
        var clipboard = TopLevel.GetTopLevel(this)?.Clipboard;
        if (clipboard == null)
        {
            _viewModel.StatusText = "Couldn't reach the clipboard.";
            return;
        }
        try
        {
            await clipboard.SetTextAsync(_viewModel.CopyAllText());
            _viewModel.StatusText = "Copied the full log to the clipboard.";
        }
        catch (Exception ex)
        {
            _viewModel.StatusText = "Copy failed: " + ex.Message;
            DebugLog.Error("diag", "Copy-all failed: " + ex.Message);
        }
    }
}
