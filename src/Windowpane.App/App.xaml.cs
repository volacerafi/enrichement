using System.IO;
using System.Windows;
using Windowpane.Core;

namespace Windowpane.App;

public partial class App : Application
{
    private PipeServer? _pipe;
    private Tray? _tray;

    protected override void OnStartup(StartupEventArgs e)
    {
        base.OnStartup(e);
        if (Environment.IsPrivilegedProcess)
        {
            Refuse("Windowpane does not run as administrator. Start it normally.");
            return;
        }

        var log = new FileAuditLog(Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "Windowpane", "logs"));
        var system = new WindowSystem();
        var gate = new Gatekeeper(system, log);
        _pipe = new PipeServer(Protocol.PipeName, Path.Combine(AppContext.BaseDirectory, "Windowpane.Mcp.exe"), gate.HandleAsync);
        try { _pipe.Start(); }
        catch (Exception error) when (error is IOException or UnauthorizedAccessException)
        {
            Refuse("Windowpane is already running. Look for its icon near the clock.");
            return;
        }

        var window = new MainWindow(gate, system, log);
        MainWindow = window;
        _tray = new Tray(gate, window);
        window.Show();
    }

    private void Refuse(string why)
    {
        MessageBox.Show(why, "Windowpane", MessageBoxButton.OK, MessageBoxImage.Information);
        Shutdown(1);
    }

    protected override void OnExit(ExitEventArgs e)
    {
        _pipe?.Dispose();
        _tray?.Dispose();
        base.OnExit(e);
    }
}
