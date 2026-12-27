using System.Runtime.InteropServices;
using System.Text;

namespace Windowpane.App;

/// <summary>
/// Every Windows function this app calls. All of them ask; none of them acts on another window.
/// The phase 1 proof test fails when anything is added here without being added there.
/// </summary>
internal static class Native
{
    public const uint ProcessQueryLimitedInformation = 0x1000;
    public const uint TokenQuery = 0x0008;
    public const int TokenElevation = 20;
    public const int WhMouseLl = 14;
    public const int WmLButtonUp = 0x0202;
    public const uint LlmhfInjected = 0x01;
    public const uint LlmhfLowerIlInjected = 0x02;

    public delegate bool EnumWindowsProc(nint window, nint param);
    public delegate nint HookProc(int code, nint message, nint data);

    [StructLayout(LayoutKind.Sequential)]
    public struct MouseHookData { public int X, Y; public uint MouseData, Flags, Time; public nint Extra; }

    [DllImport("user32.dll")] public static extern bool EnumWindows(EnumWindowsProc callback, nint param);
    [DllImport("user32.dll")] public static extern bool EnumChildWindows(nint parent, EnumWindowsProc callback, nint param);
    [DllImport("user32.dll")] public static extern bool IsWindow(nint window);
    [DllImport("user32.dll")] public static extern bool IsWindowVisible(nint window);
    [DllImport("user32.dll")] public static extern bool IsHungAppWindow(nint window);
    [DllImport("user32.dll", CharSet = CharSet.Unicode)] public static extern int GetWindowTextW(nint window, StringBuilder text, int max);
    [DllImport("user32.dll", CharSet = CharSet.Unicode)] public static extern int GetClassNameW(nint window, StringBuilder text, int max);
    [DllImport("user32.dll")] public static extern uint GetWindowThreadProcessId(nint window, out int processId);
    [DllImport("dwmapi.dll")] public static extern int DwmGetWindowAttribute(nint window, int attribute, out int value, int size);

    [DllImport("kernel32.dll", SetLastError = true)] public static extern nint OpenProcess(uint access, bool inherit, int processId);
    [DllImport("kernel32.dll")] public static extern bool CloseHandle(nint handle);
    [DllImport("kernel32.dll", CharSet = CharSet.Unicode)] public static extern bool QueryFullProcessImageNameW(nint process, int flags, StringBuilder path, ref int size);
    [DllImport("kernel32.dll")] public static extern bool GetProcessTimes(nint process, out long created, out long exited, out long kernel, out long user);
    [DllImport("kernel32.dll", CharSet = CharSet.Unicode)] public static extern int GetPackageFamilyName(nint process, ref int length, StringBuilder? name);
    [DllImport("kernel32.dll")] public static extern bool GetNamedPipeClientProcessId(nint pipe, out int processId);
    [DllImport("advapi32.dll")] public static extern bool OpenProcessToken(nint process, uint access, out nint token);
    [DllImport("advapi32.dll")] public static extern bool GetTokenInformation(nint token, int kind, out int value, int size, out int needed);

    // Our own window only: tells a real mouse click from one made by a program.
    [DllImport("user32.dll", SetLastError = true)] public static extern nint SetWindowsHookExW(int hook, HookProc callback, nint module, uint thread);
    [DllImport("user32.dll")] public static extern bool UnhookWindowsHookEx(nint hook);
    [DllImport("user32.dll")] public static extern nint CallNextHookEx(nint hook, int code, nint message, nint data);
    [DllImport("kernel32.dll", CharSet = CharSet.Unicode)] public static extern nint GetModuleHandleW(string? name);

    [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode)]
    public struct WinTrustFileInfo { public int Size; public string Path; public nint File; public nint KnownSubject; }

    [StructLayout(LayoutKind.Sequential)]
    public struct WinTrustData
    {
        public int Size; public nint PolicyCallback; public nint SipClient; public int UiChoice; public int Revocation;
        public int UnionChoice; public nint FileInfo; public int StateAction; public nint StateData; public nint UrlReference;
        public int ProviderFlags; public int UiContext; public nint SignatureSettings;
    }

    [DllImport("wintrust.dll")] public static extern int WinVerifyTrust(nint window, ref Guid action, ref WinTrustData data);
}
