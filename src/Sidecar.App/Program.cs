using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.ApplicationLifetimes;
using Avalonia.Threading;
using Sidecar.App.Services;
using Sidecar.Core.Config;
using Velopack;

namespace Sidecar.App;

internal static class Program
{
    [STAThread]
    public static void Main(string[] args)
    {
        // First, before anything else starts: the installer and updates run Sidecar to set itself up, and it exits after.
        VelopackApp.Build().Run();
        using var single = SingleSidecar.Claim(AppSettings.BrowserProfileFolder, () => Dispatcher.UIThread.Post(ShowFirstWindow));
        if (single is null) return;   // the Sidecar already running comes forward instead
        BuildAvaloniaApp().StartWithClassicDesktopLifetime(args);
    }

    private static void ShowFirstWindow()
    {
        if (Application.Current?.ApplicationLifetime is not IClassicDesktopStyleApplicationLifetime { MainWindow: { } window }) return;
        if (window.WindowState == WindowState.Minimized) window.WindowState = WindowState.Normal;
        window.Activate();
    }

    public static AppBuilder BuildAvaloniaApp() =>
        AppBuilder.Configure<App>().UsePlatformDetect().LogToTrace();
}
