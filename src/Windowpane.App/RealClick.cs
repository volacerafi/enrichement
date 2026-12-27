using System.Diagnostics;
using System.Runtime.InteropServices;

namespace Windowpane.App;

/// <summary>
/// Tells the user's own mouse click from one made by a program. Windows marks made-up mouse input,
/// and a button pressed through UI Automation comes with no mouse input at all; both are turned down.
/// This raises the bar. It does not stop hostile software that already runs as the user.
/// </summary>
internal sealed class RealClick : IDisposable
{
    private readonly Native.HookProc _callback;
    private readonly nint _hook;
    private long _lastReal = long.MinValue;

    public RealClick()
    {
        _callback = OnMouse;
        _hook = Native.SetWindowsHookExW(Native.WhMouseLl, _callback, Native.GetModuleHandleW(null), 0);
    }

    /// <summary>True once for each real click, and only right after it. Without the hook: never.</summary>
    public bool Take()
    {
        var last = _lastReal;
        _lastReal = long.MinValue;
        return _hook != 0 && last != long.MinValue && Stopwatch.GetElapsedTime(last) < TimeSpan.FromMilliseconds(700);
    }

    internal static bool IsReal(uint flags) => (flags & (Native.LlmhfInjected | Native.LlmhfLowerIlInjected)) == 0;

    private nint OnMouse(int code, nint message, nint data)
    {
        if (code >= 0 && message == Native.WmLButtonUp)
        {
            // Only that it happened and whether it was real; the place is not kept.
            var real = IsReal(Marshal.PtrToStructure<Native.MouseHookData>(data).Flags);
            _lastReal = real ? Stopwatch.GetTimestamp() : long.MinValue;
        }
        return Native.CallNextHookEx(_hook, code, message, data);
    }

    public void Dispose()
    {
        if (_hook != 0) Native.UnhookWindowsHookEx(_hook);
    }
}
