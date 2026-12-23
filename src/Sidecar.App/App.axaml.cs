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
            var layoutPath = WindowLayout.PathFor(store);
            viewModel.Lists.Chosen = WindowLayout.Load(layoutPath).Playthroughs ?? new Dictionary<string, string>();
            viewModel.Reference.SectionsOf = new(WindowLayout.Load(layoutPath).Sections ?? new Dictionary<string, string>(), StringComparer.OrdinalIgnoreCase);
            viewModel.Reference.Pictures = Services.Pictures.PagePictures.ForThisMachine;
            viewModel.Reference.ShowPictures();
            viewModel.Lists.NoLookup = new(WindowLayout.Load(layoutPath).NoLookup ?? [], StringComparer.OrdinalIgnoreCase);
            viewModel.Plays.Records = WindowLayout.Load(layoutPath).Sessions ?? new Dictionary<string, PlayRecord>();
            // Asking for a game is a pick, so its apps start. Coming back to the last one isn't.
            if (Option(args, "--game") is { } game) viewModel.Reload(selectFolder: game);
            else if (WindowLayout.Load(layoutPath).LastGame is { } last) viewModel.Reload(selectFolder: last, launchAutostart: false);
            desktop.MainWindow = new MainWindow(layoutPath) { DataContext = viewModel };
        }
        base.OnFrameworkInitializationCompleted();
    }

    private static string? Option(string[] args, string name)
    {
        var i = Array.FindIndex(args, a => string.Equals(a, name, StringComparison.OrdinalIgnoreCase));
        return i >= 0 && i + 1 < args.Length ? args[i + 1] : null;
    }
}
