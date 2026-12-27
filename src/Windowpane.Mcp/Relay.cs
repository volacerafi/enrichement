using System.Diagnostics;
using System.IO.Pipes;
using System.Runtime.InteropServices;
using System.Text;
using ModelContextProtocol.Protocol;
using Windowpane.Core;
using Pipe = Windowpane.Core.Protocol;

namespace Windowpane.Mcp;

/// <summary>Passes one call on to the app and hands back its answer.</summary>
internal static class Relay
{
    [DllImport("kernel32.dll")]
    private static extern bool GetNamedPipeServerProcessId(nint pipe, out int processId);

    public static async Task<CallToolResult> SendAsync(Request request, CancellationToken cancel)
    {
        try
        {
            await using var pipe = new NamedPipeClientStream(".", Pipe.PipeName, PipeDirection.InOut, PipeOptions.Asynchronous | PipeOptions.CurrentUserOnly);
            await pipe.ConnectAsync(2000, cancel);
            if (!IsOurApp(pipe)) return Answer(false, "Another program is answering in place of Windowpane, so nothing was sent.");

            await pipe.WriteAsync(Encoding.UTF8.GetBytes(Pipe.Write(request) + "\n"), cancel);
            using var reader = new StreamReader(pipe, Encoding.UTF8);
            using var limit = CancellationTokenSource.CreateLinkedTokenSource(cancel);
            limit.CancelAfter(TimeSpan.FromSeconds(30));
            var reply = await reader.ReadLineAsync(limit.Token) is { } line ? Pipe.Read<Reply>(line) : null;
            return reply is null ? Answer(false, "Windowpane did not answer.") : Answer(reply.Ok, reply.Text);
        }
        catch (TimeoutException)
        {
            return Answer(false, "Windowpane is not running. Ask the user to start it.");
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException || (e is OperationCanceledException && !cancel.IsCancellationRequested))
        {
            return Answer(false, "Windowpane did not answer.");
        }
    }

    private static bool IsOurApp(NamedPipeClientStream pipe)
    {
        if (!GetNamedPipeServerProcessId(pipe.SafePipeHandle.DangerousGetHandle(), out var id)) return false;
        try
        {
            using var process = Process.GetProcessById(id);
            return string.Equals(process.MainModule?.FileName, Path.Combine(AppContext.BaseDirectory, "Windowpane.exe"), StringComparison.OrdinalIgnoreCase);
        }
        catch (Exception e) when (e is ArgumentException or InvalidOperationException or System.ComponentModel.Win32Exception) { return false; }
    }

    private static CallToolResult Answer(bool ok, string text) => new() { IsError = !ok, Content = [new TextContentBlock { Text = text }] };
}
