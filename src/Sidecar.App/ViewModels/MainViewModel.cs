using System.Collections.ObjectModel;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using Sidecar.App.Services;
using Sidecar.Core.Apps;
using Sidecar.Core.Config;

namespace Sidecar.App.ViewModels;

public sealed partial class MainViewModel : ObservableObject
{
    private readonly SettingsStore settingsStore;
    private readonly AppLauncher launcher;

    public MainViewModel(SettingsStore settingsStore, AppLauncher launcher)
    {
        this.settingsStore = settingsStore;
        this.launcher = launcher;
        Notes = new NotesViewModel(msg => StatusMessage = msg);
        Reload();
    }

    public ObservableCollection<GameEntry> Games { get; } = [];
    public ObservableCollection<PageViewModel> Pages { get; } = [];
    public ObservableCollection<AppButtonViewModel> Apps { get; } = [];
    public NotesViewModel Notes { get; }

    [ObservableProperty] private GameEntry? selectedGame;
    [ObservableProperty] private PageViewModel? selectedPage;
    [ObservableProperty] private string configFolder = "";
    [ObservableProperty] private string? statusMessage;
    [ObservableProperty] private string? gameProblems;

    public bool HasGames => Games.Count > 0;
    public bool HasNoGames => Games.Count == 0;
    public bool HasPages => Pages.Count > 0;
    public bool HasApps => Apps.Count > 0;
    public string WindowTitle => SelectedGame is null ? "Sidecar" : $"{SelectedGame.DisplayName} - Sidecar";

    /// <summary>What to say where the pages would be, when there are none to show.</summary>
    public string? PagesHint => HasPages || HasNoGames ? null
        : SelectedGame is null ? "Pick a game to get started."
        : SelectedGame.Config is null ? "This game's settings couldn't be read."
        : "No pages for this game yet. Add one in Settings.";
    public bool NeedsPages => !HasPages && SelectedGame is not null;
    public SettingsStore SettingsStore => settingsStore;

    /// <summary>
    /// Re-reads settings and every game, selecting the given folder (or keeping the current one).
    /// Autostart apps launch only when asked: re-reading after a settings change isn't a new pick.
    /// </summary>
    public void Reload(string? selectFolder = null, bool launchAutostart = true)
    {
        var (settings, error) = settingsStore.Load();
        ConfigFolder = settings.EffectiveConfigFolder;
        if (error is not null) StatusMessage = error;

        var keep = selectFolder ?? SelectedGame?.FolderName;
        Games.Clear();
        foreach (var game in GameLibrary.Load(ConfigFolder)) Games.Add(game);
        OnPropertyChanged(nameof(HasGames));
        OnPropertyChanged(nameof(HasNoGames));

        var match = Games.FirstOrDefault(g => string.Equals(g.FolderName, keep, StringComparison.OrdinalIgnoreCase));
        suppressAutostart = !launchAutostart;
        try
        {
            if (!ReferenceEquals(match, SelectedGame)) SelectedGame = match;
            else ShowGame(match, launchAutostart: false);
        }
        finally { suppressAutostart = false; }
    }

    private bool suppressAutostart;

    partial void OnSelectedGameChanged(GameEntry? value) => ShowGame(value, launchAutostart: !suppressAutostart);

    private void ShowGame(GameEntry? game, bool launchAutostart)
    {
        FillGame(game, launchAutostart);
        OnPropertyChanged(nameof(HasPages));
        OnPropertyChanged(nameof(PagesHint));
        OnPropertyChanged(nameof(NeedsPages));
        OnPropertyChanged(nameof(HasApps));
        OnPropertyChanged(nameof(WindowTitle));
    }

    private void FillGame(GameEntry? game, bool launchAutostart)
    {
        Pages.Clear();
        Apps.Clear();
        GameProblems = game is { Problems.Count: > 0 } ? string.Join("\n", game.Problems) : null;
        Notes.Show(game);
        if (game?.Config is not { } config) { SelectedPage = null; return; }

        foreach (var page in config.Pages.Where(p => GameLibrary.IsWebUrl(p.Url)))
            Pages.Add(new PageViewModel(page.Title, new Uri(page.Url)));
        SelectedPage = Pages.FirstOrDefault();
        foreach (var app in config.Apps.Where(a => !string.IsNullOrWhiteSpace(a.Path)))
            Apps.Add(new AppButtonViewModel(app, LaunchApp));

        if (launchAutostart) _ = LaunchAutostartAsync(config);
    }

    private async Task LaunchAutostartAsync(GameConfig config)
    {
        var errors = new List<string>();
        // Listing processes takes a moment; keep it off the UI thread.
        var launched = await Task.Run(() => launcher.LaunchAutostart(config, (app, e) => errors.Add($"Couldn't start {app.Name}: {e.Message}")));
        if (errors.Count > 0) StatusMessage = string.Join("  ", errors);
        foreach (var app in Apps.Where(a => launched.Contains(a.App))) app.ShowStarted();
    }

    private void LaunchApp(AppButtonViewModel button)
    {
        var app = button.App;
        try
        {
            launcher.Launch(app);
            button.ShowStarted();
            if (StatusMessage == button.StartError) StatusMessage = null;   // the earlier failure is over
        }
        catch (Exception e) when (e is System.ComponentModel.Win32Exception or InvalidOperationException or IOException)
        {
            StatusMessage = button.StartError = $"Couldn't start {app.Name}: {e.Message}";
        }
    }

    [RelayCommand]
    private void DismissStatus() => StatusMessage = null;
}

public sealed partial class PageViewModel(string title, Uri url) : ObservableObject
{
    public string Title { get; } = string.IsNullOrWhiteSpace(title) ? url.Host : title;
    public Uri Url { get; } = url;

    /// <summary>Where the page is now, which following links moves away from Url.</summary>
    [ObservableProperty, NotifyPropertyChangedFor(nameof(Address))] private Uri current = url;
    [ObservableProperty] private bool canGoBack;
    [ObservableProperty] private bool canGoForward;

    /// <summary>The current address, without the scheme, "www." or a lone slash.</summary>
    public string Address
    {
        get
        {
            var text = Current.Authority + Current.GetComponents(UriComponents.PathAndQuery | UriComponents.Fragment | UriComponents.KeepDelimiter, UriFormat.SafeUnescaped);
            if (text.StartsWith("www.", StringComparison.OrdinalIgnoreCase)) text = text[4..];
            return text.IndexOf('/') == text.Length - 1 ? text.TrimEnd('/') : text;
        }
    }
}

public sealed partial class AppButtonViewModel(AppConfig app, Action<AppButtonViewModel> launch) : ObservableObject
{
    public string Name { get; } = string.IsNullOrWhiteSpace(app.Name) ? Path.GetFileNameWithoutExtension(app.Path) : app.Name;
    public string ToolTip { get; } = app.Path;
    public AppConfig App { get; } = app;

    /// <summary>Briefly true after a start, so the button can say so.</summary>
    [ObservableProperty] private bool justStarted;
    private int starts;

    /// <summary>What the last failed start said, so a later success can take it down.</summary>
    public string? StartError { get; set; }

    public async void ShowStarted()
    {
        var mine = ++starts;
        JustStarted = true;
        await Task.Delay(TimeSpan.FromSeconds(4));
        if (mine == starts) JustStarted = false;   // a later start keeps it up for its own 4 seconds
    }

    [RelayCommand]
    private void Launch() => launch(this);
}
