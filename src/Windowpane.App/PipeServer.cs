using System.IO;
using System.IO.Pipes;
using System.Text;
using Windowpane.Core;

namespace Windowpane.App;

/// <summary>
/// The only way in: a pipe that the current Windows user alone can open, and on which only our own
/// MCP server, started from <paramref name="clientPath"/>, is answered.
/// </summary>
internal sealed class PipeServer(string pipeName, string clientPath, Func<Request, CancellationToken, Task<Reply>> handle) : IDisposable
{
    private readonly CancellationTokenSource _closed = new();

    /// <summary>Throws when another program already holds the name.</summary>
    public void Start() => _ = AcceptAsync(Create(first: true));

    private NamedPipeServerStream Create(bool first) => new(
        pipeName, PipeDirection.InOut, NamedPipeServerStream.MaxAllowedServerInstances, PipeTransmissionMode.Byte,
        PipeOptions.Asynchronous | PipeOptions.CurrentUserOnly | (first ? PipeOptions.FirstPipeInstance : PipeOptions.None));

    private async Task AcceptAsync(NamedPipeServerStream pipe)
    {
        while (!_closed.IsCancellationRequested)
        {
            try { await pipe.WaitForConnectionAsync(_closed.Token); }
            catch (OperationCanceledException) { break; }
            catch (IOException)
            {
                // The client was gone before we got to it.
                pipe.Disconnect();
                continue;
            }
            var connected = pipe;
            // The next one is there before this one can end, so the name is never free.
            pipe = Create(first: false);
            _ = Task.Run(() => ServeAsync(connected));
        }
        pipe.Dispose();
    }

    private async Task ServeAsync(NamedPipeServerStream pipe)
    {
        using var connection = pipe;
        using var ended = CancellationTokenSource.CreateLinkedTokenSource(_closed.Token);
        try
        {
            if (!IsOurClient(pipe)) return;
            using var idle = CancellationTokenSource.CreateLinkedTokenSource(ended.Token);
            idle.CancelAfter(TimeSpan.FromSeconds(10));
            if (await ReadLineAsync(pipe, idle.Token) is not { } line || Protocol.Read<Request>(line) is not { Tool: not null } request) return;

            var reply = await handle(request, ended.Token);
            await pipe.WriteAsync(Encoding.UTF8.GetBytes(Protocol.Write(reply) + "\n"), ended.Token);
            pipe.WaitForPipeDrain();
        }
        catch (Exception e) when (e is IOException or OperationCanceledException or ObjectDisposedException) { }
    }

    private bool IsOurClient(NamedPipeServerStream pipe) =>
        Native.GetNamedPipeClientProcessId(pipe.SafePipeHandle.DangerousGetHandle(), out var processId)
        && AppIdentifier.PathOf(processId) is { } path
        && string.Equals(path, clientPath, StringComparison.OrdinalIgnoreCase);

    private static async Task<string?> ReadLineAsync(Stream stream, CancellationToken cancel)
    {
        var buffer = new byte[Protocol.MaxRequestChars];
        var length = 0;
        while (length < buffer.Length)
        {
            var read = await stream.ReadAsync(buffer.AsMemory(length), cancel);
            if (read == 0) return null;
            var end = Array.IndexOf(buffer, (byte)'\n', length, read);
            if (end >= 0) return Encoding.UTF8.GetString(buffer, 0, end);
            length += read;
        }
        return null;
    }

    public void Dispose() => _closed.Cancel();
}
