using Autofac;
using Avalonia;
using Avalonia.Controls.ApplicationLifetimes;
using Avalonia.Markup.Xaml;
using Sidecar.App.Services;
using Sidecar.App.ViewModels;
using Sidecar.App.Views;
using Sidecar.Core.Config;

namespace Sidecar.App;

public partial class App : Application
{
    public override void Initialize() => AvaloniaXamlLoader.Load(this);

    public override void OnFrameworkInitializationCompleted()
    {
        if (ApplicationLifetime is IClassicDesktopStyleApplicationLifetime desktop)
        {
            var args = desktop.Args ?? [];
            // --settings <path>: use another settings file (development, or a second setup).
            // --game <folder>: open that game at startup, e.g. from a desktop shortcut.
            var settingsPath = Option(args, "--settings");
            var store = settingsPath is null ? SettingsStore.ForCurrentUser() : new SettingsStore(Path.GetFullPath(settingsPath));
            var layoutPath = WindowLayout.PathFor(store);
            var layout = WindowLayout.Load(layoutPath);
            // Before any window, so every web view gets the engine that runs extensions.
            BrowserEngine.Start();
            var builder = new ContainerBuilder();
            SidecarParts.AddWindowParts(builder);
            SidecarParts.AddThisMachine(builder, store, layout);
            var window = new MainWindow(layoutPath, builder.Build());
            var viewModel = (MainViewModel)window.DataContext!;
            // Asking for a game is a pick, so its apps start. Coming back to the last one isn't.
            if (Option(args, "--game") is { } game) viewModel.Reload(selectFolder: game);
            else if (layout.LastGame is { } last) viewModel.Reload(selectFolder: last, launchAutostart: false);
            desktop.MainWindow = window;
        }
        base.OnFrameworkInitializationCompleted();
    }

    private static string? Option(string[] args, string name)
    {
        var i = Array.FindIndex(args, a => string.Equals(a, name, StringComparison.OrdinalIgnoreCase));
        return i >= 0 && i + 1 < args.Length ? args[i + 1] : null;
    }
}
