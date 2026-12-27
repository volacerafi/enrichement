using System.Diagnostics;
using System.Windows.Automation;
using Windowpane.Core;

namespace Windowpane.App;

/// <summary>
/// Reads one window through UI Automation, top to bottom. It only asks for properties and text:
/// the phase 1 proof test lists what it may touch. Password boxes are skipped with all that is in them.
/// </summary>
internal sealed class UiaReader
{
    /// <summary>What is asked about every element. No value in it: that is asked for only once the element is known not to be a password box.</summary>
    private static readonly CacheRequest Outline = MakeOutline();

    private static readonly string[] SecretNames =
    [
        "password", "passcode", "passphrase", "passwort", "contraseña", "mot de passe", "senha", "recovery phrase", "seed phrase",
        "recovery key", "secret key", "private key", "security code", "verification code", "one-time code", "cvv", "cvc", "pin code",
    ];

    private int _busy;

    public Task<WindowReading> ReadAsync(nint window, ReadLimits limits, CancellationToken cancel)
    {
        // A read that hangs in another app keeps its thread. No second one until it is back.
        if (Interlocked.Exchange(ref _busy, 1) == 1) return Task.FromException<WindowReading>(new TimeoutException());

        var done = new TaskCompletionSource<WindowReading>(TaskCreationOptions.RunContinuationsAsynchronously);
        var thread = new Thread(() =>
        {
            try { done.TrySetResult(Read(window, limits, cancel)); }
            catch (OperationCanceledException) { done.TrySetCanceled(cancel); }
            catch (Exception e) { done.TrySetException(e); }
            finally { Volatile.Write(ref _busy, 0); }
        }) { IsBackground = true, Name = "window reader" };
        thread.SetApartmentState(ApartmentState.MTA);
        thread.Start();
        return done.Task;
    }

    private static WindowReading Read(nint window, ReadLimits limits, CancellationToken cancel)
    {
        var clock = Stopwatch.StartNew();
        var items = new List<WindowItem>();
        int nodes = 0, chars = 0;
        var partial = false;

        AutomationElement root;
        using (Outline.Activate()) root = AutomationElement.FromHandle(window);

        var pending = new Stack<(AutomationElement Element, int Depth)>();
        pending.Push((root, 0));
        while (pending.TryPop(out var next))
        {
            cancel.ThrowIfCancellationRequested();
            if (++nodes > limits.MaxNodes || chars >= limits.MaxChars || clock.ElapsedMilliseconds > limits.BudgetMs)
            {
                partial = true;
                break;
            }
            try
            {
                var element = next.Element;
                var type = (element.GetCachedPropertyValue(AutomationElement.ControlTypeProperty) as ControlType) ?? ControlType.Custom;
                // Not even its name, and nothing below it.
                if (element.GetCachedPropertyValue(AutomationElement.IsPasswordProperty) is not false) continue;
                if (type == ControlType.ScrollBar || type == ControlType.TitleBar || type == ControlType.Separator || type == ControlType.Thumb) continue;

                var name = (element.GetCachedPropertyValue(AutomationElement.NameProperty) as string ?? "").Trim();
                var readsChildren = true;

                if (type == ControlType.Text)
                {
                    Add(new WindowItem(ItemKind.Text, name));
                }
                else if (type == ControlType.Edit || type == ControlType.Document || type == ControlType.ComboBox)
                {
                    var text = IsSecret(name) || (type == ControlType.Document && HoldsPassword(element)) ? "" : TextOf(element, limits.MaxChars - chars, ref partial);
                    var isShort = text.Length <= 200 && !text.AsSpan().ContainsAny('\r', '\n');
                    Add(new WindowItem(ItemKind.Control, name, RoleOf(type), isShort && text.Length > 0 ? text : null, Enabled: IsEnabled(element)));
                    if (!isShort) Add(new WindowItem(ItemKind.Text, text));
                    // What is in it was just read, or must not be.
                    readsChildren = type == ControlType.Document && text.Length == 0 && !IsSecret(name);
                }
                else if (name.Length > 0 && !IsContainer(type))
                {
                    Add(new WindowItem(ItemKind.Control, name, RoleOf(type), On: StateOf(element), Enabled: IsEnabled(element)));
                }

                if (!readsChildren) continue;
                if (next.Depth >= limits.MaxDepth) { partial = true; continue; }
                AutomationElementCollection children;
                using (Outline.Activate()) children = element.FindAll(TreeScope.Children, Automation.ControlViewCondition);
                for (var i = children.Count - 1; i >= 0; i--) pending.Push((children[i], next.Depth + 1));
            }
            catch (ElementNotAvailableException)
            {
                // Gone since it was listed.
                partial = true;
            }
        }
        // Nothing at all from a window that is no longer there is not an empty window.
        if (items.Count == 0 && partial) throw new ElementNotAvailableException();
        return new WindowReading(items, partial);

        void Add(WindowItem item)
        {
            items.Add(item);
            chars += item.Text.Length + (item.Value?.Length ?? 0);
        }
    }

    private static CacheRequest MakeOutline()
    {
        var request = new CacheRequest { AutomationElementMode = AutomationElementMode.Full, TreeScope = TreeScope.Element };
        request.Add(AutomationElement.NameProperty);
        request.Add(AutomationElement.ControlTypeProperty);
        request.Add(AutomationElement.IsPasswordProperty);
        request.Add(AutomationElement.IsEnabledProperty);
        request.Add(TogglePattern.ToggleStateProperty);
        return request;
    }

    /// <summary>The words in a field. Asks once more whether it is a password box: a "show password" button can change that.</summary>
    private static string TextOf(AutomationElement element, int max, ref bool partial)
    {
        if (element.GetCurrentPropertyValue(AutomationElement.IsPasswordProperty) is not false) return "";
        string text;
        if (element.TryGetCurrentPattern(TextPattern.Pattern, out var pattern) && pattern is TextPattern document)
            text = document.DocumentRange.GetText(max + 1);
        else
            text = element.GetCurrentPropertyValue(ValuePattern.ValueProperty) as string ?? "";
        if (text.Length > max)
        {
            partial = true;
            text = text[..max];
        }
        return text.Trim();
    }

    /// <summary>The text of a whole page could hold what is in a password box on it.</summary>
    private static bool HoldsPassword(AutomationElement element) =>
        element.FindFirst(TreeScope.Descendants, new PropertyCondition(AutomationElement.IsPasswordProperty, true)) is not null;

    private static bool IsSecret(string name) => SecretNames.Any(s => name.Contains(s, StringComparison.OrdinalIgnoreCase));

    private static bool IsEnabled(AutomationElement element) => element.GetCachedPropertyValue(AutomationElement.IsEnabledProperty) is not false;

    private static bool? StateOf(AutomationElement element) =>
        element.GetCachedPropertyValue(TogglePattern.ToggleStateProperty, true) switch
        {
            ToggleState.On => true,
            ToggleState.Off => false,
            _ => null,
        };

    /// <summary>These only hold other controls.</summary>
    private static bool IsContainer(ControlType type) =>
        type == ControlType.Window || type == ControlType.Pane || type == ControlType.Group || type == ControlType.Custom
        || type == ControlType.ToolBar || type == ControlType.MenuBar || type == ControlType.List || type == ControlType.Table
        || type == ControlType.DataGrid || type == ControlType.Tree || type == ControlType.Tab || type == ControlType.StatusBar;

    /// <summary>"ControlType.MenuItem" as "menu item".</summary>
    private static string RoleOf(ControlType type)
    {
        var name = type.ProgrammaticName[(type.ProgrammaticName.LastIndexOf('.') + 1)..];
        return string.Concat(name.Select((c, i) => char.IsUpper(c) && i > 0 ? $" {char.ToLowerInvariant(c)}" : char.ToLowerInvariant(c).ToString()));
    }
}
