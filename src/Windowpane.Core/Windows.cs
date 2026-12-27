namespace Windowpane.Core;

/// <summary>A top-level window as Windows lists it, before anything is known about whose it is.</summary>
public sealed record WindowInfo(nint Handle, int ProcessId, string Title, string ClassName, string? Path);

/// <summary>
/// Which program a window belongs to. Built only when the path is known and the program is
/// either a Windows package or carries a valid signature; otherwise there is no identity.
/// </summary>
public sealed record AppIdentity(
    int ProcessId,
    long ProcessStart,
    string Path,
    string? PackageFamily,
    string? Signer,
    string ProductName,
    string Description,
    string WindowClass,
    bool IsOwnApp = false,
    bool IsElevated = false)
{
    public string ExeName => System.IO.Path.GetFileNameWithoutExtension(Path);

    public string DisplayName
    {
        get
        {
            var name = !string.IsNullOrWhiteSpace(Description) ? Description.Trim() : !string.IsNullOrWhiteSpace(ProductName) ? ProductName.Trim() : ExeName;
            // Notepad describes itself as "Notepad.exe".
            return name.Length > 4 && name.EndsWith(".exe", StringComparison.OrdinalIgnoreCase) ? name[..^4] : name;
        }
    }

    /// <summary>What a permission is tied to. Null when the program cannot be proven, which means no.</summary>
    public string? Key =>
        string.IsNullOrWhiteSpace(Path) || (string.IsNullOrWhiteSpace(PackageFamily) && string.IsNullOrWhiteSpace(Signer))
            ? null
            : $"{Path.ToLowerInvariant()}|{PackageFamily?.ToLowerInvariant()}|{Signer}";
}

public enum ItemKind { Text, Control }

/// <summary>One line of a window: words, or a control with its name and state.</summary>
public sealed record WindowItem(ItemKind Kind, string Text, string Role = "", string? Value = null, bool? On = null, bool Enabled = true);

/// <param name="IsPartial">The window holds more than was read.</param>
public sealed record WindowReading(IReadOnlyList<WindowItem> Items, bool IsPartial);

public sealed record ReadLimits(int MaxNodes = 3000, int MaxDepth = 60, int MaxChars = 20_000, int BudgetMs = 4000);

/// <summary>The part that touches Windows. It can look and nothing else.</summary>
public interface IWindowSystem
{
    IReadOnlyList<WindowInfo> Windows();

    /// <summary>Whose window this is right now; null when it is gone or cannot be identified.</summary>
    AppIdentity? Identify(nint handle);

    Task<WindowReading> ReadAsync(nint handle, ReadLimits limits, CancellationToken cancel);
}
