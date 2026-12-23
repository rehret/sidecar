using System.Collections.ObjectModel;
using Sidecar.Core.Apps;
using Sidecar.Core.Config;

namespace Sidecar.App.ViewModels;

/// <summary>The game's apps: the buttons in the sidebar, and starting them.</summary>
/// <param name="status">The line at the bottom of the window, which says when an app couldn't start.</param>
public sealed class GameApps(AppLauncher launcher, StatusLine status)
{
    public ObservableCollection<AppButtonViewModel> Apps { get; } = [];

    public bool HasApps => Apps.Count > 0;

    /// <summary>Shows a game's apps, the ones with a path.</summary>
    public void Show(GameEntry? game)
    {
        var oldApps = Apps.ToList();
        Apps.Clear();
        foreach (var app in (game as ReadableGame)?.Config.Apps.Where(a => !string.IsNullOrWhiteSpace(a.Path)) ?? []) Apps.Add(new AppButtonViewModel(app, Launch));
        foreach (var failed in oldApps.Where(a => a.StartError is not null))
        {
            // The message stays with its app; once that app is changed or gone, it's out of date.
            if (Apps.FirstOrDefault(a => a.IsFor(failed.App)) is { } same) same.StartError = failed.StartError;
            else if (status.Message == failed.StartError) status.Message = null;
        }
    }

    public Task LaunchAutostartAsync(GameConfig config) => LaunchAsync(onError => launcher.LaunchAutostart(config, onError));

    /// <summary>Starts the game's apps that aren't running.</summary>
    public async Task LaunchAllAsync()
    {
        var apps = Apps.Select(a => a.App).ToList();
        if (await LaunchAsync(onError => launcher.LaunchMissing(apps, onError))) status.Message = "Your apps are running already.";
    }

    /// <summary>True when there was nothing to start.</summary>
    private async Task<bool> LaunchAsync(Func<Action<AppConfig, Exception>, IReadOnlyList<AppConfig>> launch)
    {
        var errors = new List<string>();
        // Listing processes takes a moment; keep it off the UI thread.
        var launched = await Task.Run(() => launch((app, e) => errors.Add($"Couldn't start {app.Name}: {e.Message}")));
        if (errors.Count > 0) status.Message = string.Join("  ", errors);
        foreach (var app in Apps.Where(a => launched.Contains(a.App))) app.ShowStarted();
        return launched.Count + errors.Count == 0;
    }

    private void Launch(AppButtonViewModel button)
    {
        var app = button.App;
        try
        {
            launcher.Launch(app);
            button.ShowStarted();
            if (status.Message == button.StartError) status.Message = null;   // the earlier failure is over
        }
        catch (Exception e) when (e is System.ComponentModel.Win32Exception or InvalidOperationException or IOException)
        {
            status.Message = button.StartError = $"Couldn't start {app.Name}: {e.Message}";
        }
    }
}
