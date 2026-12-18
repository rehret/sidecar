using Avalonia;
using Avalonia.Controls.ApplicationLifetimes;
using Avalonia.Markup.Xaml;
using Sidecar.App.ViewModels;
using Sidecar.App.Views;
using Sidecar.Core.Apps;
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
            var viewModel = new MainViewModel(store, AppLauncher.ForThisMachine());
            if (Option(args, "--game") is { } game) viewModel.Reload(selectFolder: game);
            desktop.MainWindow = new MainWindow(WindowLayout.PathFor(store)) { DataContext = viewModel };
        }
        base.OnFrameworkInitializationCompleted();
    }

    private static string? Option(string[] args, string name)
    {
        var i = Array.FindIndex(args, a => string.Equals(a, name, StringComparison.OrdinalIgnoreCase));
        return i >= 0 && i + 1 < args.Length ? args[i + 1] : null;
    }
}
