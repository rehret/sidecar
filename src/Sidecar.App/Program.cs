using Avalonia;
using Velopack;

namespace Sidecar.App;

internal static class Program
{
    [STAThread]
    public static void Main(string[] args)
    {
        // First, before anything else starts: the installer and updates run Sidecar to set itself up, and it exits after.
        VelopackApp.Build().Run();
        BuildAvaloniaApp().StartWithClassicDesktopLifetime(args);
    }

    public static AppBuilder BuildAvaloniaApp() =>
        AppBuilder.Configure<App>().UsePlatformDetect().LogToTrace();
}
