namespace Windowpane.Core;

/// <summary>
/// Programs that can never be allowed. Compiled in on purpose: Claude Code runs as the same
/// user and can edit files, so there is no settings file to change.
/// The idea of these lists comes from Skyfall (MIT, see THIRD-PARTY-NOTICES.md).
/// </summary>
public static class BlockList
{
    private static readonly string[] SecretWords =
    [
        "1password", "bitwarden", "keepass", "lastpass", "dashlane", "enpass", "proton pass", "protonpass", "nordpass",
        "roboform", "keeper password", "keeperpassword", "strongbox", "sticky password", "stickypassword", "password safe",
        "pwsafe", "passwordsafe", "password manager", "zoho vault", "buttercup", "padloc", "authenticator", "authy",
        "credential manager", "ledger live", "ledger wallet", "trezor", "kleopatra", "gpg4win",
    ];

    private static readonly HashSet<string> SecretExes = Set("keeper", "passky", "psono", "rbw");

    private static readonly HashSet<string> TerminalExes = Set(
        "cmd", "powershell", "powershell_ise", "pwsh", "windowsterminal", "windowsterminalpreview", "wt", "conhost",
        "openconsole", "bash", "sh", "zsh", "wsl", "wslhost", "ubuntu", "debian", "mintty", "git-bash", "git-cmd", "msys2", "cygwin",
        "alacritty", "wezterm-gui", "wezterm", "hyper", "tabby", "warp", "rio", "kitty", "ghostty", "conemu", "conemu64",
        "conemuc", "conemuc64", "cmder", "fluentterminal.app", "terminus", "putty", "kitty_portable", "mobaxterm", "securecrt",
        "xshell", "termius", "wscript", "cscript", "mshta", "autohotkey", "autohotkey64", "autohotkey32", "autohotkeyu64");

    private static readonly string[] TerminalWords = ["terminal", "powershell", "command prompt", "command processor", "console window host"];

    private static readonly HashSet<string> TerminalClasses = Set(
        "ConsoleWindowClass", "PseudoConsoleWindow", "CASCADIA_HOSTING_WINDOW_CLASS", "mintty", "VirtualConsoleClass", "PuTTY");

    /// <summary>Editors and coding agents with a terminal in their window.</summary>
    private static readonly HashSet<string> EditorExes = Set(
        "code", "code - insiders", "vscodium", "codium", "cursor", "windsurf", "antigravity", "antigravity ide", "kiro", "trae", "zed", "devenv",
        "idea", "idea64", "pycharm", "pycharm64", "webstorm", "webstorm64", "goland", "goland64", "clion", "clion64",
        "rider", "rider64", "rubymine64", "phpstorm64", "rustrover64", "datagrip64", "dataspell64", "studio", "studio64",
        "rstudio", "positron", "emacs", "runemacs", "gvim", "nvim-qt", "neovide", "fleet", "claude", "codex");

    private static readonly string[] EditorWords = ["visual studio code", "jetbrains", "microsoft visual studio"];

    /// <summary>File Explorer is here because it also shows the classic Control Panel in the same kind of window.</summary>
    private static readonly HashSet<string> SettingsExes = Set(
        "systemsettings", "systemsettingsadminflows", "control", "explorer", "mmc", "regedit", "regedt32", "taskmgr", "msconfig",
        "gpedit", "secpol", "rundll32", "optionalfeatures", "useraccountcontrolsettings", "netplwiz", "powertoys.settings");

    private static readonly HashSet<string> PromptExes = Set(
        "consent", "credentialuibroker", "logonui", "lockapp", "sechealthui", "securityhealthsystray", "securityhealthhost",
        "smartscreen", "lsass", "winlogon", "pickerhost", "msiexec", "openwith", "webauthn", "ngctasks", "microsoft.aad.brokerplugin");

    private static readonly HashSet<string> PromptClasses = Set("Credential Dialog Xaml Host", "$$$Secure UAP Dummy Window Class For Interim Dialog");

    private static readonly string[] PromptPackages =
        ["microsoft.sechealthui_", "microsoft.credentialdialoghost_", "microsoft.lockapp_", "microsoft.aad.brokerplugin_", "microsoft.accountscontrol_"];

    private static readonly HashSet<string> BrowserExes = Set(
        "chrome", "msedge", "firefox", "brave", "opera", "opera_gx", "launcher", "vivaldi", "arc", "iexplore", "chromium", "thorium",
        "librewolf", "waterfox", "floorp", "zen", "tor", "palemoon", "seamonkey", "maxthon", "yandex", "browser", "duckduckgo",
        "comet", "dia", "atlas", "msedgewebview2", "whale", "sidekick", "avastbrowser", "avgbrowser", "ccleanerbrowser");

    private static readonly string[] BrowserWords =
        ["google chrome", "chromium", "microsoft edge", "firefox", "brave browser", "opera browser", "internet browser", "web browser", "tor browser", "vivaldi"];

    /// <summary>These run any program, so their own name and signature say nothing about what is in the window.</summary>
    private static readonly HashSet<string> HostExes = Set(
        "java", "javaw", "python", "pythonw", "node", "electron", "dotnet", "applicationframehost", "wwahost", "dllhost", "svchost", "nw", "deno", "bun", "ruby", "rubyw", "perl", "wine", "love");

    /// <summary>Why this program can never be allowed; null when the user may decide.</summary>
    public static string? Reason(AppIdentity app)
    {
        if (app.IsOwnApp) return "this app's own window";
        if (app.IsElevated) return "runs as administrator";

        var exe = app.ExeName;
        if (SecretExes.Contains(exe) || Says(app, SecretWords)) return "password manager";
        if (PromptExes.Contains(exe) || PromptClasses.Contains(app.WindowClass) || InPackage(app, PromptPackages)) return "Windows security prompt";
        if (TerminalExes.Contains(exe) || TerminalClasses.Contains(app.WindowClass) || Says(app, TerminalWords)) return "terminal";
        if (EditorExes.Contains(exe) || Says(app, EditorWords)) return "has a terminal inside";
        if (SettingsExes.Contains(exe) || InPackage(app, ["windows.immersivecontrolpanel_"])) return "Windows settings and system tools";
        if (BrowserExes.Contains(exe) || Says(app, BrowserWords)) return "web browser (blocked in phases 1 and 2)";
        if (HostExes.Contains(exe)) return "runs other programs, so it cannot be identified";
        return null;
    }

    /// <summary>Looks at every name the program carries, so renaming the file is not enough.</summary>
    private static bool Says(AppIdentity app, string[] words)
    {
        string[] names = [app.ExeName, app.ProductName, app.Description, app.PackageFamily ?? "", app.Signer ?? ""];
        return names.Any(name => words.Any(word => name.Contains(word, StringComparison.OrdinalIgnoreCase)));
    }

    private static bool InPackage(AppIdentity app, string[] prefixes) =>
        app.PackageFamily is { } family && prefixes.Any(p => family.StartsWith(p, StringComparison.OrdinalIgnoreCase));

    private static HashSet<string> Set(params string[] names) => new(names, StringComparer.OrdinalIgnoreCase);
}
