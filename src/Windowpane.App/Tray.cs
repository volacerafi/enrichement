using System.Drawing;
using System.Drawing.Drawing2D;
using System.Windows;
using Windowpane.Core;
using Forms = System.Windows.Forms;

namespace Windowpane.App;

/// <summary>The icon near the clock: shows whether reading is on, and can stop it.</summary>
internal sealed class Tray : IDisposable
{
    private readonly Forms.NotifyIcon _icon = new();
    private readonly Icon _on = Draw(Color.FromArgb(31, 111, 84));
    private readonly Icon _off = Draw(Color.FromArgb(179, 38, 30));

    public Tray(Gatekeeper gate, Window window)
    {
        var menu = new Forms.ContextMenuStrip();
        menu.Items.Add("Open Windowpane", null, (_, _) => Open(window));
        menu.Items.Add("Stop", null, (_, _) => gate.Stop("user"));
        menu.Items.Add("Exit", null, (_, _) => window.Close());
        _icon.ContextMenuStrip = menu;
        _icon.DoubleClick += (_, _) => Open(window);
        gate.Changed += () => window.Dispatcher.BeginInvoke(() => Show(gate));
        Show(gate);
        _icon.Visible = true;
    }

    private void Show(Gatekeeper gate)
    {
        _icon.Icon = gate.IsStopped ? _off : _on;
        _icon.Text = gate.IsStopped ? "Windowpane: stopped" : $"Windowpane: {gate.Allowed.Count} apps allowed";
    }

    private static void Open(Window window)
    {
        window.Show();
        window.WindowState = WindowState.Normal;
        window.Activate();
    }

    /// <summary>A window with four panes.</summary>
    private static Icon Draw(Color color)
    {
        using var bitmap = new Bitmap(32, 32);
        using (var g = Graphics.FromImage(bitmap))
        using (var brush = new SolidBrush(color))
        {
            g.SmoothingMode = SmoothingMode.None;
            g.FillRectangle(brush, 2, 2, 28, 28);
            foreach (var x in (int[])[6, 17])
                foreach (var y in (int[])[6, 17])
                    g.FillRectangle(Brushes.White, x, y, 9, 9);
        }
        return Icon.FromHandle(bitmap.GetHicon());
    }

    public void Dispose()
    {
        _icon.Visible = false;
        _icon.Dispose();
    }
}
