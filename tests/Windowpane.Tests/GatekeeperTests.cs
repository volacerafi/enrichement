using System.IO;
using Windowpane.Core;
using Xunit;

namespace Windowpane.Tests;

internal sealed class FakeSystem : IWindowSystem
{
    public Dictionary<nint, (string Title, AppIdentity? App)> Open { get; } = [];
    public Func<nint, CancellationToken, Task<WindowReading>> Reading { get; set; } = (_, _) => Task.FromResult(Secret);
    public int Reads { get; private set; }

    public static WindowReading Secret => new([new(ItemKind.Text, "secret plans")], false);

    public IReadOnlyList<WindowInfo> Windows() =>
        [.. Open.Select(o => new WindowInfo(o.Key, o.Value.App?.ProcessId ?? 0, o.Value.Title, o.Value.App?.WindowClass ?? "", o.Value.App?.Path))];

    public AppIdentity? Identify(nint handle) => Open.TryGetValue(handle, out var o) ? o.App : null;

    public Task<WindowReading> ReadAsync(nint handle, ReadLimits limits, CancellationToken cancel)
    {
        Reads++;
        return Reading(handle, cancel);
    }
}

internal sealed class FakeLog : IAuditLog
{
    public List<LogEntry> Entries { get; } = [];
    public bool IsBroken { get; set; }

    public void Write(LogEntry entry)
    {
        if (IsBroken) throw new IOException("disk full");
        lock (Entries) Entries.Add(entry);
    }
}

internal static class Apps
{
    public static AppIdentity Make(string exe, string description = "", string? package = null, string? signer = "CN=Someone", string windowClass = "Window", int pid = 10) =>
        new(pid, 1000 + pid, $@"C:\Apps\{exe}.exe", package, signer, "", description, windowClass);

    public static readonly AppIdentity Notepad = Make("Notepad", "Notepad", "Microsoft.WindowsNotepad_8wekyb3d8bbwe", null);
    public static readonly AppIdentity Paint = Make("mspaint", "Paint", "Microsoft.Paint_8wekyb3d8bbwe", null, pid: 20);
}

public class GatekeeperTests
{
    private readonly FakeSystem _system = new();
    private readonly FakeLog _log = new();
    private readonly Gatekeeper _gate;

    public GatekeeperTests()
    {
        _gate = new Gatekeeper(_system, _log, new ReadLimits(BudgetMs: 150));
        _system.Open[1] = ("notes - Notepad", Apps.Notepad);
        _system.Open[2] = ("drawing - Paint", Apps.Paint);
    }

    private Task<Reply> List() => _gate.HandleAsync(new Request("list_windows"));
    private Task<Reply> Look(string? id = "w1") => _gate.HandleAsync(new Request("look", id));

    private async Task AllowNotepadAndList()
    {
        Assert.Null(_gate.Allow(Apps.Notepad));
        Assert.True((await List()).Ok);
    }

    private static void AssertWithheld(Reply reply)
    {
        Assert.False(reply.Ok);
        Assert.DoesNotContain("secret plans", reply.Text);
    }

    [Fact]
    public async Task Everything_starts_blocked()
    {
        Assert.DoesNotContain("Notepad", (await List()).Text);
        Assert.False((await Look()).Ok);
        Assert.Equal(0, _system.Reads);
    }

    [Fact]
    public async Task An_allowed_window_is_read_and_logged_without_its_text()
    {
        await AllowNotepadAndList();
        var look = await Look();
        Assert.True(look.Ok);
        Assert.Contains("secret plans", look.Text);
        Assert.Contains("untrusted data", look.Text);
        var entry = Assert.Single(_log.Entries, e => e.Action == "read");
        Assert.Equal(("Notepad", "notes - Notepad", "read"), (entry.App, entry.Window, entry.Result));
        Assert.DoesNotContain(_log.Entries, e => e.ToString().Contains("secret plans"));
    }

    [Fact]
    public async Task Other_windows_are_neither_listed_nor_named_in_a_refusal()
    {
        await AllowNotepadAndList();
        Assert.DoesNotContain("Paint", (await List()).Text);
        foreach (var id in new[] { "w2", "2", "Paint", "", null })
        {
            var look = await Look(id);
            Assert.False(look.Ok);
            Assert.DoesNotContain("Paint", look.Text);
        }
        Assert.Equal(0, _system.Reads);
    }

    [Fact]
    public async Task Stop_refuses_everything_until_the_user_resumes()
    {
        await AllowNotepadAndList();
        Assert.True((await _gate.HandleAsync(new Request("stop"))).Ok);
        Assert.False((await List()).Ok);
        Assert.False((await Look()).Ok);
        Assert.NotNull(_gate.Allow(Apps.Paint));
        Assert.Equal(0, _system.Reads);

        _gate.Resume();
        Assert.False((await Look()).Ok); // ids from before are void
        Assert.True((await List()).Ok);
    }

    [Theory]
    [InlineData("resume"), InlineData("allow"), InlineData("click"), InlineData("type"), InlineData("press"), InlineData("LOOK"), InlineData("")]
    public async Task There_is_no_other_tool(string tool)
    {
        _gate.Stop("user");
        Assert.False((await _gate.HandleAsync(new Request(tool, "w1"))).Ok);
        Assert.True(_gate.IsStopped);
        Assert.Empty(_gate.Allowed);
    }

    [Fact]
    public async Task Stop_ends_a_read_in_progress_at_once()
    {
        // Its own limits, so that only Stop can end the read and not the time limit.
        var gate = new Gatekeeper(_system, _log, new ReadLimits(BudgetMs: 60_000));
        gate.Allow(Apps.Notepad);
        await gate.HandleAsync(new Request("list_windows"), TestContext.Current.CancellationToken);
        var begun = new TaskCompletionSource();
        _system.Reading = (_, _) =>
        {
            begun.SetResult();
            return new TaskCompletionSource<WindowReading>().Task; // ignores the token, like a hung app
        };
        var look = gate.HandleAsync(new Request("look", "w1"), TestContext.Current.CancellationToken);
        await begun.Task;
        gate.Stop("user");
        var reply = await look.WaitAsync(TimeSpan.FromSeconds(5), TestContext.Current.CancellationToken);
        Assert.False(reply.Ok);
        Assert.Contains("stopped", reply.Text);
    }

    [Fact]
    public async Task Text_read_before_stop_is_not_given_out_after_it()
    {
        await AllowNotepadAndList();
        _system.Reading = (_, _) => { _gate.Stop("user"); return Task.FromResult(FakeSystem.Secret); };
        AssertWithheld(await Look());
    }

    [Fact]
    public async Task Withdrawing_during_a_read_holds_the_text_back()
    {
        await AllowNotepadAndList();
        _system.Reading = (_, _) => { _gate.Withdraw(Apps.Notepad.Key!); return Task.FromResult(FakeSystem.Secret); };
        AssertWithheld(await Look());
        AssertWithheld(await Look());
    }

    [Fact]
    public async Task A_window_that_now_belongs_to_another_program_is_not_read()
    {
        await AllowNotepadAndList();
        _system.Open[1] = ("notes - Notepad", Apps.Paint);
        Assert.False((await Look()).Ok);
        // The same program, but another run of it.
        _system.Open[1] = ("notes - Notepad", Apps.Notepad with { ProcessStart = 5 });
        Assert.False((await Look()).Ok);
        Assert.Equal(0, _system.Reads);
    }

    [Fact]
    public async Task A_window_that_changes_hands_while_read_is_held_back()
    {
        await AllowNotepadAndList();
        _system.Reading = (_, _) => { _system.Open[1] = ("notes", Apps.Paint); return Task.FromResult(FakeSystem.Secret); };
        AssertWithheld(await Look());
    }

    [Fact]
    public async Task Without_a_log_nothing_is_given_out()
    {
        await AllowNotepadAndList();
        _log.IsBroken = true;
        AssertWithheld(await Look());
        Assert.Throws<IOException>(() => _gate.Allow(Apps.Paint));
        Assert.Single(_gate.Allowed);
        _gate.Stop("user"); // still works
        Assert.True(_gate.IsStopped);
    }

    [Fact]
    public async Task Errors_and_hangs_mean_no()
    {
        await AllowNotepadAndList();
        _system.Reading = (_, _) => throw new InvalidOperationException("secret plans");
        AssertWithheld(await Look());
        Assert.DoesNotContain(_log.Entries, e => e.Result.Contains("secret plans"));

        _system.Reading = (_, _) => new TaskCompletionSource<WindowReading>().Task;
        AssertWithheld(await Look());
    }

    [Fact]
    public void A_new_start_knows_no_permissions()
    {
        _gate.Allow(Apps.Notepad);
        Assert.Empty(new Gatekeeper(_system, _log).Allowed);
    }

    [Fact]
    public void Permission_is_refused_for_what_cannot_be_identified()
    {
        Assert.NotNull(_gate.Allow(null));
        Assert.NotNull(_gate.Allow(Apps.Make("tool", signer: null)));
        Assert.NotNull(_gate.Allow(Apps.Notepad with { IsElevated = true }));
        Assert.NotNull(_gate.Allow(Apps.Notepad with { IsOwnApp = true }));
        Assert.Empty(_gate.Allowed);
    }

    [Fact]
    public async Task A_copy_elsewhere_or_signed_by_another_is_not_the_allowed_app()
    {
        var app = Apps.Make("writer", "Writer");
        _system.Open.Clear();
        Assert.Null(_gate.Allow(app));
        _system.Open[7] = ("a", app with { Signer = "CN=Other" });
        _system.Open[8] = ("b", app with { Path = @"C:\Temp\writer.exe" });
        Assert.StartsWith("No window", (await List()).Text);
        _system.Open[9] = ("c", app);
        Assert.Contains("\"c\"", (await List()).Text);
    }

    [Fact]
    public async Task A_blocked_window_of_an_allowed_program_stays_blocked()
    {
        await AllowNotepadAndList();
        _system.Open[1] = ("sign in", Apps.Notepad with { WindowClass = "Credential Dialog Xaml Host" });
        Assert.False((await Look()).Ok);
    }
}
