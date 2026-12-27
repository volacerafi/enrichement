using System.Text;
using Windowpane.Core;

namespace Windowpane.App;

/// <summary>The windows on the screen and whose they are.</summary>
internal sealed class WindowSystem : IWindowSystem
{
    private readonly UiaReader _reader = new();

    public IReadOnlyList<WindowInfo> Windows()
    {
        var windows = new List<WindowInfo>();
        Native.EnumWindows((window, _) =>
        {
            // Cloaked windows are visible to Windows but not to the person.
            if (!Native.IsWindowVisible(window) || IsCloaked(window)) return true;
            if (Describe(window) is { Title.Length: > 0 } info) windows.Add(info);
            return true;
        }, 0);
        return windows;
    }

    public AppIdentity? Identify(nint handle) =>
        Describe(handle) is { } info ? AppIdentifier.Identify(info.ProcessId, info.ClassName) : null;

    public Task<WindowReading> ReadAsync(nint handle, ReadLimits limits, CancellationToken cancel) =>
        Native.IsHungAppWindow(handle)
            ? Task.FromException<WindowReading>(new TimeoutException())
            : _reader.ReadAsync(handle, limits, cancel);

    private static WindowInfo? Describe(nint window)
    {
        if (!Native.IsWindow(window)) return null;
        Native.GetWindowThreadProcessId(window, out var processId);
        if (processId == 0) return null;
        var className = ClassOf(window);
        if (className == "ApplicationFrameWindow")
        {
            // Older Store apps are drawn inside a frame of another process: the app is the window in it.
            // Not found: the frame's own process is on the block list.
            var inner = 0;
            Native.EnumChildWindows(window, (child, _) =>
            {
                if (ClassOf(child) != "Windows.UI.Core.CoreWindow") return true;
                Native.GetWindowThreadProcessId(child, out inner);
                return false;
            }, 0);
            if (inner != 0) processId = inner;
        }
        var title = new StringBuilder(512);
        Native.GetWindowTextW(window, title, title.Capacity);
        return new WindowInfo(window, processId, title.ToString(), className, AppIdentifier.PathOf(processId));
    }

    private static string ClassOf(nint window)
    {
        var name = new StringBuilder(256);
        Native.GetClassNameW(window, name, name.Capacity);
        return name.ToString();
    }

    private static bool IsCloaked(nint window) => Native.DwmGetWindowAttribute(window, 14, out var cloaked, sizeof(int)) == 0 && cloaked != 0;
}
