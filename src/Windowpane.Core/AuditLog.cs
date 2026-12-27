using System.Text.Json;

namespace Windowpane.Core;

/// <summary>Holds app, window title, action and result. Never text from inside a window.</summary>
public sealed record LogEntry(DateTimeOffset Time, string App, string Window, string Action, string Result);

public interface IAuditLog
{
    /// <summary>Throws when the entry could not be kept; the caller must then give nothing out.</summary>
    void Write(LogEntry entry);
}

/// <summary>One JSON line per entry, one file per month, on this PC only.</summary>
public sealed class FileAuditLog(string folder) : IAuditLog
{
    private readonly Lock _lock = new();

    public string Folder => folder;

    public event Action<LogEntry>? Written;

    public void Write(LogEntry entry)
    {
        entry = entry with { App = Clean(entry.App), Window = Clean(entry.Window) };
        lock (_lock)
        {
            Directory.CreateDirectory(folder);
            File.AppendAllText(Path.Combine(folder, $"{entry.Time:yyyy-MM}.jsonl"), JsonSerializer.Serialize(entry) + "\n");
        }
        Written?.Invoke(entry);
    }

    private static string Clean(string text) => Listing.OneLine(text, 200);
}
