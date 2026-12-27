namespace Windowpane.Core;

public sealed record AllowedApp(string Key, string Name, string Path);

/// <summary>
/// Every rule is enforced here. Requests come in through <see cref="HandleAsync"/>, which can
/// list, read and stop. <see cref="Allow"/> and <see cref="Resume"/> are only called by the
/// app's own window, after a real click. Permissions live in memory and end with the app.
/// </summary>
public sealed class Gatekeeper(IWindowSystem system, IAuditLog log, ReadLimits? limits = null, TimeProvider? clock = null)
{
    private sealed record Target(nint Handle, int ProcessId, long ProcessStart, string Key);

    private readonly ReadLimits _limits = limits ?? new ReadLimits();
    private readonly TimeProvider _clock = clock ?? TimeProvider.System;
    private readonly Lock _lock = new();
    private readonly SemaphoreSlim _oneAtATime = new(1, 1);
    private readonly Dictionary<string, AllowedApp> _allowed = [];
    private readonly Dictionary<string, Target> _targets = [];
    private CancellationTokenSource _running = new();
    private bool _stopped;
    /// <summary>Goes up with each stop and each withdrawn permission, so an answer begun before is not given out.</summary>
    private int _epoch;
    private int _nextWindow;
    private int _snapshot;

    private const string StoppedText = "Windowpane is stopped. Only the user can turn it on again, in the Windowpane window.";
    private const string NotAllowedText =
        "No. That is not an open window of an app the user has allowed. Call list_windows for the current ones. "
        + "Only the user can allow an app, by clicking Allow in the Windowpane window.";

    public event Action? Changed;

    public bool IsStopped { get { lock (_lock) return _stopped; } }

    public IReadOnlyList<AllowedApp> Allowed { get { lock (_lock) return [.. _allowed.Values]; } }

    /// <summary>Why this app cannot be allowed; null when the user may allow it.</summary>
    public static string? WhyNever(AppIdentity? app) =>
        app is null ? "cannot be identified"
        : BlockList.Reason(app) ?? (app.Key is null ? "not signed, so it cannot be identified" : null);

    // -- For the app's own window ------------------------------------------------------------

    /// <summary>Returns why not, or null when the app is now allowed.</summary>
    public string? Allow(AppIdentity? app)
    {
        var reason = WhyNever(app);
        if (reason is null && IsStopped) reason = "Windowpane is stopped";
        Record(app?.DisplayName ?? "unknown", "", "allow", reason is null ? "allowed by user" : $"refused: {reason}");
        if (reason is not null) return reason;
        lock (_lock) _allowed[app!.Key!] = new AllowedApp(app.Key!, app.DisplayName, app.Path);
        Changed?.Invoke();
        return null;
    }

    public void Withdraw(string key)
    {
        AllowedApp? app;
        CancellationTokenSource running;
        lock (_lock)
        {
            if (!_allowed.Remove(key, out app)) return;
            running = EndEpoch();
        }
        running.Cancel();
        Changed?.Invoke();
        TryRecord(app.Name, "", "withdraw", "blocked by user");
    }

    public void Resume()
    {
        Record("Windowpane", "", "resume", "turned on by user");
        lock (_lock) _stopped = false;
        Changed?.Invoke();
    }

    /// <summary>Stops at once, whoever asks. A log that cannot be written does not hold it up.</summary>
    public void Stop(string by)
    {
        CancellationTokenSource running;
        lock (_lock)
        {
            _stopped = true;
            running = EndEpoch();
        }
        running.Cancel();
        Changed?.Invoke();
        TryRecord("Windowpane", "", "stop", $"stopped by {by}");
    }

    /// <summary>Call inside the lock, and cancel what it returns outside of it.</summary>
    private CancellationTokenSource EndEpoch()
    {
        _epoch++;
        _targets.Clear();
        var running = _running;
        _running = new CancellationTokenSource();
        return running;
    }

    // -- For Claude --------------------------------------------------------------------------

    public async Task<Reply> HandleAsync(Request request, CancellationToken cancel = default)
    {
        try
        {
            switch (request.Tool)
            {
                case Protocol.Stop:
                    Stop("Claude");
                    return new Reply(true, "Stopped. Only the user can turn Windowpane on again.");
                case Protocol.ListWindows:
                    return await OneAtATime(request, _ => Task.FromResult(ListWindows()), cancel);
                case Protocol.Look:
                    return await OneAtATime(request, stop => LookAsync(request, stop), cancel);
                default:
                    TryRecord("unknown", "", "other", "refused: no such tool");
                    return new Reply(false, "Windowpane has no such tool. It can only list allowed windows, read them, and stop.");
            }
        }
        catch (OperationCanceledException)
        {
            TryRecord("unknown", "", ActionOf(request), "cancelled");
            return new Reply(false, IsStopped ? StoppedText : "The request was cancelled. Nothing was read.");
        }
        catch (Exception error)
        {
            // The kind of error only: its message could quote a window.
            TryRecord("unknown", "", ActionOf(request), $"error: {error.GetType().Name}");
            return new Reply(false, "Something went wrong, so nothing was read.");
        }
    }

    private async Task<Reply> OneAtATime(Request request, Func<CancellationToken, Task<Reply>> work, CancellationToken cancel)
    {
        CancellationTokenSource both;
        lock (_lock)
        {
            if (_stopped)
            {
                TryRecord("unknown", "", ActionOf(request), "refused: stopped");
                return new Reply(false, StoppedText);
            }
            both = CancellationTokenSource.CreateLinkedTokenSource(cancel, _running.Token);
        }
        using (both)
        {
            await _oneAtATime.WaitAsync(both.Token);
            try { return await work(both.Token); }
            finally { _oneAtATime.Release(); }
        }
    }

    private Reply ListWindows()
    {
        int epoch;
        HashSet<string> paths;
        lock (_lock)
        {
            epoch = _epoch;
            paths = new(_allowed.Values.Select(a => a.Path), StringComparer.OrdinalIgnoreCase);
        }

        var found = new List<(WindowInfo Window, AppIdentity App)>();
        foreach (var window in system.Windows())
        {
            if (window.Path is null || !paths.Contains(window.Path)) continue;
            if (system.Identify(window.Handle) is { } app && IsAllowed(app)) found.Add((window, app));
        }

        var lines = new List<string>();
        lock (_lock)
        {
            if (_stopped || epoch != _epoch) return new Reply(false, _stopped ? StoppedText : "Permissions just changed. Ask again.");
            foreach (var (window, app) in found)
            {
                var id = _targets.FirstOrDefault(t => t.Value.Handle == window.Handle && t.Value.ProcessId == app.ProcessId && t.Value.ProcessStart == app.ProcessStart).Key;
                if (id is null)
                {
                    id = $"w{++_nextWindow}";
                    _targets[id] = new Target(window.Handle, app.ProcessId, app.ProcessStart, app.Key!);
                }
                lines.Add($"- {id}: {Listing.OneLine(app.DisplayName, 200)}, \"{Listing.OneLine(window.Title, 300)}\"");
            }
        }
        Record("Windowpane", "", "list", $"{lines.Count} allowed windows");

        const string others = "Windows of other apps are not shown: the user has not allowed them. Only the user can, in the Windowpane window.";
        return new Reply(true, lines.Count == 0
            ? "No window of an allowed app is open. " + others
            : others + "\n" + Listing.Untrusted(string.Join('\n', lines)));
    }

    private async Task<Reply> LookAsync(Request request, CancellationToken stop)
    {
        Target? target;
        int epoch;
        lock (_lock)
        {
            epoch = _epoch;
            target = request.Window is { } id ? _targets.GetValueOrDefault(id) : null;
        }

        var app = target is null ? null : system.Identify(target.Handle);
        if (target is null || app is null || !Matches(target, app) || !IsAllowed(app))
        {
            Record("unknown", "", "read", "refused: not allowed");
            return new Reply(false, NotAllowedText);
        }
        var title = system.Windows().FirstOrDefault(w => w.Handle == target.Handle)?.Title ?? "";

        WindowReading reading;
        try
        {
            // The app may hang inside a call to it, so the wait has an end of its own.
            reading = await system.ReadAsync(target.Handle, _limits, stop)
                .WaitAsync(TimeSpan.FromMilliseconds(_limits.BudgetMs * 2), _clock, stop);
        }
        catch (TimeoutException)
        {
            Record(app.DisplayName, title, "read", "failed: window did not answer");
            return new Reply(false, "The window did not answer in time, so nothing was read.");
        }
        catch (OperationCanceledException)
        {
            TryRecord(app.DisplayName, title, "read", "stopped before the text was given out");
            return new Reply(false, IsStopped ? StoppedText : "The request was cancelled. Nothing was given out.");
        }

        // The window may have changed hands while it was read.
        var after = system.Identify(target.Handle);
        if (after is null || !Matches(target, after) || !IsAllowed(after))
        {
            Record(app.DisplayName, title, "read", "refused: the window changed");
            return new Reply(false, NotAllowedText);
        }

        var text = Listing.Untrusted(Listing.Render(app.DisplayName, title, reading, request.Find, Interlocked.Increment(ref _snapshot)));

        // Written down before anything is given out: no record, no text.
        Record(app.DisplayName, title, "read", reading.IsPartial ? "read in part" : "read");
        lock (_lock)
        {
            if (_stopped) return new Reply(false, StoppedText);
            if (epoch != _epoch) return new Reply(false, NotAllowedText);
        }
        return new Reply(true, text);
    }

    private bool IsAllowed(AppIdentity app)
    {
        if (WhyNever(app) is not null) return false;
        lock (_lock) return !_stopped && _allowed.ContainsKey(app.Key!);
    }

    private static bool Matches(Target target, AppIdentity app) =>
        target.ProcessId == app.ProcessId && target.ProcessStart == app.ProcessStart && target.Key == app.Key;

    private static string ActionOf(Request request) => request.Tool == Protocol.Look ? "read" : "list";

    private void Record(string app, string window, string action, string result) =>
        log.Write(new LogEntry(_clock.GetLocalNow(), app, window, action, result));

    private void TryRecord(string app, string window, string action, string result)
    {
        try { Record(app, window, action, result); }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException) { }
    }
}
