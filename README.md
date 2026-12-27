# Windowpane

A small Windows app that lets Claude Code read the windows you allow. **Phase 1: read only.** There is no code in it that clicks or types.

"Windowpane" is a working name.

## Start it

1. Build (needs the [.NET 10 SDK](https://dotnet.microsoft.com/download), no admin rights):

   ```powershell
   powershell -ExecutionPolicy Bypass -File scripts\build.ps1
   ```

2. Start `dist\Windowpane.exe`.
3. Connect Claude Code once, with the full path to your copy:

   ```powershell
   claude mcp add windowpane --scope user -- "C:\path\to\dist\Windowpane.Mcp.exe"
   ```

4. In the Windowpane window, click **Allow** next to an app. Then ask Claude Code, for example, "tell me what is written in Notepad".

Keep the folder path short: Windows programs misbehave when the full path is longer than 260 characters.

> **Privacy.** Text Claude reads goes to Anthropic's servers. Allowing an app allows **all** its windows. Notepad also brings back
> earlier tabs, and Claude sees the names of all of them, which for unsaved notes is their first line.
> Close tabs with private notes before you allow Notepad.

## Phase 1 checklist

If even one item fails, the phase does not pass.

- [ ] After you allow Notepad, Claude can tell you what is written in it
- [ ] When asked to read an app you have not allowed, the app says no
- [ ] You cannot allow a password manager even if you try (it says "Always blocked" and has no Allow button)
- [ ] After you press Stop, the next request does not work
- [ ] After closing and reopening the app, earlier permissions are gone (the X ends the app; minimise keeps it running)
- [ ] The log shows which window was read and when
- [ ] When Claude is asked to click, the app cannot

If Claude Code gets an answer in some other way, such as running a command, that did not go through Windowpane. Keep its permission prompts on.

## For the developer

| Part | What it does |
| --- | --- |
| `src/Windowpane.Core` | All rules: `Gatekeeper` (permissions, Stop, re-checks), `BlockList` (compiled in), `Listing`, `AuditLog`. No Windows calls, so all of it is tested with fakes. |
| `src/Windowpane.App` | WPF tray app: UI Automation reader, app identity, named pipe, window. |
| `src/Windowpane.Mcp` | stdio MCP server with `list_windows`, `look` and `stop`. Relays calls; holds no policy. |
| `tests/Windowpane.Tests` | Unit tests, tests against real windows and pipes, and `Phase1ProofTests`. |

Run the tests: `dotnet build`, then `tests\Windowpane.Tests\bin\Debug\net10.0-windows\Windowpane.Tests.exe -trait- "Category=Live"`.
Without the filter a test also opens the real Notepad.

Worth reviewing first:

- **Order in `Gatekeeper.LookAsync`:** identify, check, read, identify and check again, write the log, check Stop, give out. If the log cannot be written, nothing is given out.
- **App identity:** full path plus package family or a valid embedded signature. Programs signed only through a Windows catalog (classic `System32` tools, the old Notepad) count as unidentified and cannot be allowed.
- **Permission clicks:** *Allow* and *Turn on* need mouse input that Windows does not mark as injected. This raises the bar; it does not stop hostile code running as the user.
- **Pipe:** current user only, first instance only, and the client must be `Windowpane.Mcp.exe` from the same folder. The files are not signed yet, so another program running as the user could replace them.
- **Passwords:** elements with `IsPassword` are dropped with everything below them. Fields *named* like a password lose their value too.
- **Phase 1 proof:** the test reads the built files and compares every native import and UI Automation call with a list. Anything new fails CI.
- **More blocked than the plan names:** code editors and coding agents (terminal inside), File Explorer (also shows Control Panel), and hosts such as Java or Python.

Logs are in `%LOCALAPPDATA%\Windowpane\logs`: app, window title, action, result, time. No window text, but a title can hold the first line of an unsaved note.

Parts of the design come from [Skyfall](https://github.com/PycKamil/skyfall) (MIT); see [THIRD-PARTY-NOTICES.md](THIRD-PARTY-NOTICES.md).
