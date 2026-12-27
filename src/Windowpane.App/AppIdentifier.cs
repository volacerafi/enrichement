using System.Diagnostics;
using System.Runtime.InteropServices;
using System.Security.Cryptography.X509Certificates;
using System.Text;
using Windowpane.Core;

namespace Windowpane.App;

/// <summary>Finds out which program a process is: full path, and package or valid signature.</summary>
internal static class AppIdentifier
{
    public static string? PathOf(int processId)
    {
        var process = Native.OpenProcess(Native.ProcessQueryLimitedInformation, false, processId);
        if (process == 0) return null;
        try { return PathOf(process); }
        finally { Native.CloseHandle(process); }
    }

    /// <summary>Null whenever something about the process cannot be found out.</summary>
    public static AppIdentity? Identify(int processId, string windowClass)
    {
        // Held open to the end, so the process id cannot be given to another program meanwhile.
        var process = Native.OpenProcess(Native.ProcessQueryLimitedInformation, false, processId);
        if (process == 0) return null;
        try
        {
            if (PathOf(process) is not { } path) return null;
            if (!Native.GetProcessTimes(process, out var started, out _, out _, out _)) return null;
            var version = FileVersionInfo.GetVersionInfo(path);
            var package = PackageOf(process);
            return new AppIdentity(
                processId, started, path, package,
                // A package was checked by Windows when it was installed; its files carry no signature of their own.
                package is null ? SignerOf(path) : null,
                version.ProductName ?? "", version.FileDescription ?? "", windowClass,
                IsOwnApp: processId == Environment.ProcessId || IsOurs(path),
                IsElevated: IsElevated(process));
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException) { return null; }
        finally { Native.CloseHandle(process); }
    }

    private static bool IsOurs(string path) =>
        string.Equals(Path.GetDirectoryName(path), AppContext.BaseDirectory.TrimEnd('\\'), StringComparison.OrdinalIgnoreCase)
        && Path.GetFileName(path).StartsWith("Windowpane", StringComparison.OrdinalIgnoreCase);

    private static string? PathOf(nint process)
    {
        var path = new StringBuilder(32768);
        var size = path.Capacity;
        return Native.QueryFullProcessImageNameW(process, 0, path, ref size) ? path.ToString() : null;
    }

    private static string? PackageOf(nint process)
    {
        var length = 0;
        // 122: the buffer is too small, which means that there is a name.
        if (Native.GetPackageFamilyName(process, ref length, null) != 122) return null;
        var name = new StringBuilder(length);
        return Native.GetPackageFamilyName(process, ref length, name) == 0 ? name.ToString() : null;
    }

    /// <summary>A process that does not say counts as elevated.</summary>
    private static bool IsElevated(nint process)
    {
        if (!Native.OpenProcessToken(process, Native.TokenQuery, out var token)) return true;
        try { return !Native.GetTokenInformation(token, Native.TokenElevation, out var elevated, sizeof(int), out _) || elevated != 0; }
        finally { Native.CloseHandle(token); }
    }

    /// <summary>Who signed the file, when Windows accepts the signature. Never goes online for it.</summary>
    internal static string? SignerOf(string path)
    {
        var file = new Native.WinTrustFileInfo { Size = Marshal.SizeOf<Native.WinTrustFileInfo>(), Path = path };
        var pointer = Marshal.AllocHGlobal(file.Size);
        Marshal.StructureToPtr(file, pointer, false);
        try
        {
            var action = new Guid("00AAC56B-CD44-11d0-8CC2-00C04FC295EE");
            var data = new Native.WinTrustData
            {
                Size = Marshal.SizeOf<Native.WinTrustData>(),
                UiChoice = 2, // no windows
                Revocation = 0,
                UnionChoice = 1, // a file
                FileInfo = pointer,
                StateAction = 0,
                ProviderFlags = 0x1000 | 0x10, // from the local cache only, no revocation check
            };
            if (Native.WinVerifyTrust(-1, ref action, ref data) != 0) return null;
#pragma warning disable SYSLIB0057 // The replacement cannot read the signer of a program file.
            using var certificate = X509Certificate.CreateFromSignedFile(path);
#pragma warning restore SYSLIB0057
            return $"{certificate.Subject} [{certificate.GetCertHashString()}]";
        }
        catch (System.Security.Cryptography.CryptographicException) { return null; }
        finally
        {
            Marshal.DestroyStructure<Native.WinTrustFileInfo>(pointer);
            Marshal.FreeHGlobal(pointer);
        }
    }
}
