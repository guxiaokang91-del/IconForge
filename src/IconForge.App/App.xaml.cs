using System;
using System.Windows;
using IconForge.App.Core;

namespace IconForge.App;

public partial class App : Application
{
    protected override void OnStartup(StartupEventArgs e)
    {
        // Headless double-click proxy for aliased extensions: IconForge.exe --open "G:\Dfat.aat"
        if (e.Args.Length >= 2 && e.Args[0].Equals("--open", StringComparison.OrdinalIgnoreCase))
        {
            ShutdownMode = ShutdownMode.OnExplicitShutdown;
            int code = ExtensionAliasService.OpenAliasedFileHeadless(e.Args[1]);
            Shutdown(code);
            return;
        }

        base.OnStartup(e);
        string? initialTarget = e.Args.Length > 0 ? e.Args[0] : null;
        var window = new MainWindow(initialTarget);
        window.Show();
    }
}
