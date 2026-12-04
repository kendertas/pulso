using System;
using System.Threading;
using System.Windows;

namespace Pulso;

public partial class App : Application
{
    Mutex? instance;
    protected override void OnStartup(StartupEventArgs e)
    {
        base.OnStartup(e);
        if (Pulso.Startup.HandleConfiguration(e.Args) is int exitCode) { Shutdown(exitCode); return; }
        instance = new Mutex(true,@"Local\Pulso.594D2EA5",out bool first);
        if (!first) { Shutdown(); return; }
        MainWindow = new Widget();
        MainWindow.Show();
    }
    protected override void OnExit(ExitEventArgs e) { instance?.Dispose(); base.OnExit(e); }
}
