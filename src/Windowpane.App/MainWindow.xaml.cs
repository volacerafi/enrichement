using System.Collections.ObjectModel;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Threading;
using Windowpane.Core;

namespace Windowpane.App;

/// <summary>One program with open windows, as the list shows it.</summary>
public sealed record AppRow(string Name, string State, Brush StateBrush, string ButtonText, bool HasButton, AppIdentity? App, bool IsAllowed)
{
    public Visibility ButtonVisibility => HasButton ? Visibility.Visible : Visibility.Collapsed;
    public string ButtonName => $"{ButtonText} {Name}";
}

public partial class MainWindow : Window
{
    private readonly Gatekeeper _gate;
    private readonly IWindowSystem _system;
    private readonly RealClick _clicks = new();
    private readonly ObservableCollection<LogEntry> _log = [];
    private readonly DispatcherTimer _timer = new() { Interval = TimeSpan.FromSeconds(5) };
    private bool _isLoading;
    /// <summary>A refusal stays readable this long; the list refreshes in between.</summary>
    private DateTime _messageUntil;

    public MainWindow(Gatekeeper gate, IWindowSystem system, FileAuditLog log)
    {
        InitializeComponent();
        (_gate, _system) = (gate, system);
        LogList.ItemsSource = _log;
        LogPath.Text = $"Saved on this PC only, in {log.Folder}. Text from windows is never saved. Closing this window ends Windowpane and all permissions.";
        log.Written += entry => Dispatcher.BeginInvoke(() =>
        {
            _log.Insert(0, entry);
            if (_log.Count > 200) _log.RemoveAt(200);
        });
        gate.Changed += () => Dispatcher.BeginInvoke(() =>
        {
            _messageUntil = default;
            Refresh();
        });
        _timer.Tick += (_, _) => { if (WindowState != WindowState.Minimized) Refresh(); };
        _timer.Start();
        Refresh();
    }

    protected override void OnClosed(EventArgs e)
    {
        _timer.Stop();
        _clicks.Dispose();
        base.OnClosed(e);
    }

    private void OnRefresh(object sender, RoutedEventArgs e) => Refresh();

    private void OnStopOrResume(object sender, RoutedEventArgs e)
    {
        // Anyone may stop. Turning on again takes a real click.
        if (!_gate.IsStopped) _gate.Stop("user");
        else if (IsRealClick()) Try(_gate.Resume);
    }

    private void OnAllowOrBlock(object sender, RoutedEventArgs e)
    {
        if (((Button)sender).DataContext is not AppRow { App: { } app } row) return;
        if (row.IsAllowed) _gate.Withdraw(app.Key!);
        else if (IsRealClick())
            Try(() =>
            {
                if (_gate.Allow(app) is { } reason) Tell($"{app.DisplayName} cannot be allowed: {reason}.");
            });
    }

    private bool IsRealClick()
    {
        if (_clicks.Take()) return true;
        Tell("Permission needs a click with your own mouse. This press came from the keyboard or from a program, so nothing was changed.");
        return false;
    }

    private void Try(Action action)
    {
        try { action(); }
        catch (Exception e) when (e is System.IO.IOException or UnauthorizedAccessException)
        {
            Tell("The log could not be written, so nothing was changed.");
        }
    }

    private void Tell(string text)
    {
        StatusDetail.Text = text;
        _messageUntil = DateTime.UtcNow.AddSeconds(8);
    }

    private async void Refresh()
    {
        ShowStatus();
        if (_isLoading) return;
        _isLoading = true;
        try
        {
            // Checking signatures reads whole program files.
            var found = await Task.Run(FindApps);
            var allowed = _gate.Allowed.Select(a => a.Key).ToHashSet();
            var rows = found.Select(f => Row(f.Name, f.App, f.App?.Key is { } key && allowed.Contains(key)))
                .OrderByDescending(r => r.IsAllowed).ThenByDescending(r => r.HasButton).ThenBy(r => r.Name, StringComparer.CurrentCultureIgnoreCase)
                .ToList();
            if (AppList.ItemsSource is not List<AppRow> shown || !shown.SequenceEqual(rows)) AppList.ItemsSource = rows;
        }
        finally { _isLoading = false; }
    }

    private List<(string Name, AppIdentity? App)> FindApps()
    {
        var apps = new Dictionary<string, (string, AppIdentity?)>(StringComparer.OrdinalIgnoreCase);
        foreach (var group in _system.Windows().Where(w => w.ProcessId != Environment.ProcessId).GroupBy(w => w.Path))
        {
            // One path can show windows of different kinds; a blocked one must not hide behind another.
            var app = group.Select(w => _system.Identify(w.Handle)).OrderBy(a => Gatekeeper.WhyNever(a) is null).FirstOrDefault();
            var name = app?.DisplayName ?? System.IO.Path.GetFileNameWithoutExtension(group.Key) ?? "Unknown program";
            apps[group.Key ?? "?"] = (name, app);
        }
        return [.. apps.Values];
    }

    private AppRow Row(string name, AppIdentity? app, bool isAllowed)
    {
        if (Gatekeeper.WhyNever(app) is { } reason) return new(name, $"Always blocked: {reason}", Look("Quiet"), "", false, app, false);
        return isAllowed
            ? new(name, "Allowed: Claude can read its windows", Look("Good"), "Block", true, app, true)
            : new(name, "Blocked", Look("Quiet"), "Allow", true, app, false);
    }

    private void ShowStatus()
    {
        var stopped = _gate.IsStopped;
        var count = _gate.Allowed.Count;
        StatusText.Text = stopped ? "Stopped" : count == 0 ? "On, nothing allowed" : $"On, {count} {(count == 1 ? "app" : "apps")} allowed";
        StatusText.Foreground = Look(stopped ? "Bad" : "Good");
        StopButton.Content = stopped ? "Turn on" : "Stop";
        StopButton.Background = StopButton.BorderBrush = Look(stopped ? "Good" : "Bad");
        if (DateTime.UtcNow < _messageUntil) return;
        StatusDetail.Text = stopped ? "Claude cannot read anything until you turn this on." : "Claude can read the apps you allow below. It cannot click or type.";
    }

    private Brush Look(string key) => (Brush)FindResource(key);
}
