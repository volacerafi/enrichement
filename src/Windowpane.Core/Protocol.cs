using System.Text.Json;

namespace Windowpane.Core;

/// <summary>What the MCP server asks the app. One JSON object per line.</summary>
public sealed record Request(string Tool, string? Window = null, string? Find = null);

/// <summary>What the app answers. <paramref name="Ok"/> is false for every refusal and error.</summary>
public sealed record Reply(bool Ok, string Text);

public static class Protocol
{
    public const string ListWindows = "list_windows";
    public const string Look = "look";
    public const string Stop = "stop";

    /// <summary>Longer than this is not a request of ours.</summary>
    public const int MaxRequestChars = 8 * 1024;

    /// <summary>Per user session, so two signed-in users do not meet.</summary>
    public static string PipeName => $"windowpane-v1-{System.Diagnostics.Process.GetCurrentProcess().SessionId}-{Environment.UserName}";

    public static string Write<T>(T message) => JsonSerializer.Serialize(message);

    public static T? Read<T>(string line) where T : class
    {
        try { return JsonSerializer.Deserialize<T>(line); }
        catch (JsonException) { return null; }
    }
}
