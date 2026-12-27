using System.IO;
using System.Reflection.Metadata;
using System.Reflection.PortableExecutable;
using System.Text;
using Xunit;

namespace Windowpane.Tests;

/// <summary>
/// Phase 1 has no code that acts. This looks inside the built files, not the source, and lists
/// what they may call; anything new fails here until a person adds it.
/// </summary>
public class Phase1ProofTests
{
    private static readonly HashSet<string> AllowedNative =
    [
        "EnumWindows", "EnumChildWindows", "IsWindow", "IsWindowVisible", "IsHungAppWindow", "GetWindowTextW", "GetClassNameW",
        "GetWindowThreadProcessId", "DwmGetWindowAttribute", "OpenProcess", "CloseHandle", "QueryFullProcessImageNameW", "GetProcessTimes",
        "GetPackageFamilyName", "GetNamedPipeClientProcessId", "GetNamedPipeServerProcessId", "OpenProcessToken", "GetTokenInformation",
        "SetWindowsHookExW", "UnhookWindowsHookEx", "CallNextHookEx", "GetModuleHandleW", "WinVerifyTrust",
    ];

    /// <summary>Reading only: no SetFocus, and of the patterns only their properties and the text.</summary>
    private static readonly HashSet<string> AllowedAutomation =
    [
        "Automation.ControlViewCondition", "AutomationElement.FromHandle", "AutomationElement.FindAll", "AutomationElement.FindFirst",
        "AutomationElement.GetCachedPropertyValue", "AutomationElement.GetCurrentPropertyValue", "AutomationElement.TryGetCurrentPattern",
        "AutomationElement.NameProperty", "AutomationElement.ControlTypeProperty", "AutomationElement.IsPasswordProperty",
        "AutomationElement.IsEnabledProperty", "AutomationElementCollection.get_Count", "AutomationElementCollection.get_Item",
        "AutomationIdentifier.get_ProgrammaticName", "CacheRequest..ctor", "CacheRequest.Add", "CacheRequest.Activate",
        "CacheRequest.set_AutomationElementMode", "CacheRequest.set_TreeScope", "PropertyCondition..ctor", "ElementNotAvailableException..ctor",
        "TogglePattern.ToggleStateProperty", "ValuePattern.ValueProperty", "TextPattern.Pattern", "TextPattern.get_DocumentRange", "TextPatternRange.GetText",
    ];

    /// <summary>Input, other ways to load native code, and the network.</summary>
    private static readonly string[] ForbiddenTypes =
    [
        "System.Windows.Forms.SendKeys", "System.Runtime.InteropServices.NativeLibrary", "System.Reflection.Emit.", "Microsoft.VisualBasic.",
        "System.Net.Http.", "System.Net.Sockets.", "System.Net.WebSockets.", "System.Net.WebClient", "System.Net.WebRequest", "System.Net.Dns",
    ];

    private static readonly string[] ForbiddenNames =
    [
        "SendInput", "mouse_event", "keybd_event", "SetCursorPos", "PostMessage", "SendMessage", "SetForegroundWindow", "GetProcAddress",
        "InjectTouchInput", "InvokePattern", "GetDelegateForFunctionPointer", "InvokeMember", "GetTypeFromProgID", "GetTypeFromCLSID", "BitBlt", "CopyFromScreen",
    ];

    public static TheoryData<string> Files => ["Windowpane.dll", "Windowpane.Core.dll", "Windowpane.Mcp.dll"];

    [Theory, MemberData(nameof(Files))]
    public void Nothing_in_the_build_can_click_type_or_go_online(string file)
    {
        var bytes = File.ReadAllBytes(Path.Combine(AppContext.BaseDirectory, file));
        using var pe = new PEReader(new MemoryStream(bytes));
        var meta = pe.GetMetadataReader();

        foreach (var handle in meta.MethodDefinitions)
        {
            var import = meta.GetMethodDefinition(handle).GetImport();
            if (import.Module.IsNil) continue;
            Assert.Contains(meta.GetString(import.Name), AllowedNative);
        }

        foreach (var handle in meta.TypeReferences)
        {
            var type = meta.GetTypeReference(handle);
            var name = $"{meta.GetString(type.Namespace)}.{meta.GetString(type.Name)}";
            Assert.DoesNotContain(ForbiddenTypes, f => name.StartsWith(f, StringComparison.Ordinal));
        }

        foreach (var handle in meta.MemberReferences)
        {
            var member = meta.GetMemberReference(handle);
            if (member.Parent.Kind != HandleKind.TypeReference) continue;
            var type = meta.GetTypeReference((TypeReferenceHandle)member.Parent);
            if (!meta.GetString(type.Namespace).StartsWith("System.Windows.Automation", StringComparison.Ordinal)) continue;
            var typeName = meta.GetString(type.Name);
            // The kinds of control are only constants.
            if (typeName == "ControlType") continue;
            Assert.Contains($"{typeName}.{meta.GetString(member.Name)}", AllowedAutomation);
        }

        // Names in the metadata are UTF-8, strings in the code UTF-16.
        string[] views = [Encoding.Latin1.GetString(bytes), Encoding.Unicode.GetString(bytes), Encoding.Unicode.GetString(bytes, 1, bytes.Length - 1)];
        foreach (var name in ForbiddenNames)
            foreach (var view in views)
                Assert.False(view.Contains(name, StringComparison.Ordinal), $"{file} mentions {name}");
    }

    [Fact]
    public void The_app_asks_for_no_special_rights()
    {
        var text = Encoding.Latin1.GetString(File.ReadAllBytes(Path.Combine(AppContext.BaseDirectory, "Windowpane.exe")));
        Assert.Contains("level=\"asInvoker\" uiAccess=\"false\"", text);
    }
}
