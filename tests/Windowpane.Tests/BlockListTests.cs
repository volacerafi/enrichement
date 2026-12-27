using Windowpane.Core;
using Xunit;

namespace Windowpane.Tests;

public class BlockListTests
{
    [Theory]
    [InlineData("1Password", "1Password")]
    [InlineData("KeePassXC", "KeePassXC")]
    [InlineData("Bitwarden", "Bitwarden")]
    [InlineData("Dashlane", "Dashlane")]
    [InlineData("harmless", "KeePass Password Safe")] // renamed file
    [InlineData("ProtonPass", "")]
    [InlineData("WindowsTerminal", "Windows Terminal Host")]
    [InlineData("cmd", "Windows Command Processor")]
    [InlineData("harmless", "Windows PowerShell")]
    [InlineData("pwsh", "")]
    [InlineData("mintty", "Terminal")]
    [InlineData("Code", "Visual Studio Code")]
    [InlineData("claude", "Claude")]
    [InlineData("Codex", "Codex")]
    [InlineData("SystemSettings", "Settings")]
    [InlineData("explorer", "Windows Explorer")]
    [InlineData("regedit", "Registry Editor")]
    [InlineData("consent", "Consent UI for administrative applications")]
    [InlineData("CredentialUIBroker", "Credential Manager UI Host")]
    [InlineData("chrome", "Google Chrome")]
    [InlineData("msedge", "Microsoft Edge")]
    [InlineData("harmless", "Firefox")]
    [InlineData("ApplicationFrameHost", "Application Frame Host")]
    [InlineData("javaw", "OpenJDK Platform binary")]
    public void Never_allowed(string exe, string description)
    {
        var app = Apps.Make(exe, description);
        Assert.NotNull(BlockList.Reason(app));
        var gate = new Gatekeeper(new FakeSystem(), new FakeLog());
        Assert.NotNull(gate.Allow(app));
        Assert.Empty(gate.Allowed);
    }

    [Theory]
    [InlineData("ConsoleWindowClass"), InlineData("CASCADIA_HOSTING_WINDOW_CLASS"), InlineData("Credential Dialog Xaml Host")]
    public void Blocked_by_the_kind_of_window(string windowClass) =>
        Assert.NotNull(BlockList.Reason(Apps.Make("harmless", windowClass: windowClass)));

    [Theory]
    [InlineData("Notepad", "Notepad"), InlineData("mspaint", "Paint"), InlineData("CalculatorApp", "Calculator")]
    [InlineData("WINWORD", "Microsoft Word"), InlineData("QRCodeReader", "QR Code Reader"), InlineData("CursorPro", "Cursor Pro")]
    public void The_user_may_decide(string exe, string description) => Assert.Null(BlockList.Reason(Apps.Make(exe, description)));
}
