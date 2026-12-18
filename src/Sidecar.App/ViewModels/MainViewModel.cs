using System.Collections.ObjectModel;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using Sidecar.App.Controls;
using Sidecar.App.Services;
using Sidecar.Core.Apps;
using Sidecar.Core.Config;
using Sidecar.Core.Lists;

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
        Lists = new ListsViewModel(msg => StatusMessage = msg, OpenLink);
        Lists.PropertyChanged += (_, e) =>
        {
            if (e.PropertyName != nameof(ListsViewModel.IsListOpen)) return;
            OnPropertyChanged(nameof(ShowsPage));
            OnPropertyChanged(nameof(ShowsPageBar));
        };
        Reload();
    }

    public ObservableCollection<GameEntry> Games { get; } = [];
    public ObservableCollection<PageViewModel> Pages { get; } = [];
    public ObservableCollection<AppButtonViewModel> Apps { get; } = [];
    public NotesViewModel Notes { get; }
    public ListsViewModel Lists { get; }

    private IDialogs? dialogs;
    public IDialogs? Dialogs { get => dialogs; set => dialogs = Notes.Dialogs = Lists.Dialogs = value; }

    [ObservableProperty] private GameEntry? selectedGame;
    [ObservableProperty] private PageViewModel? selectedPage;
    [ObservableProperty] private string configFolder = "";
    [ObservableProperty] private string? statusMessage;
    [ObservableProperty] private string? gameProblems;

    public bool HasGames => Games.Count > 0;
    public bool HasNoGames => Games.Count == 0;
    public bool HasPages => Pages.Count > 0;
    public bool HasApps => Apps.Count > 0;

    /// <summary>The center shows a page, rather than a list.</summary>
    public bool ShowsPage => !Lists.IsListOpen;
    public bool ShowsPageBar => ShowsPage && HasPages;
    public string WindowTitle => SelectedGame is null ? "Sidecar" : $"{SelectedGame.DisplayName} - Sidecar";

    /// <summary>What to say where the pages would be, when there are none to show.</summary>
    public string? PagesHint => HasPages || HasNoGames ? null
        : SelectedGame is null ? "Pick a game to get started."
        : SelectedGame.Config is null ? "This game's settings couldn't be read."
        : "No pages for this game yet. Add one with + in the sidebar.";
    public bool HasGame => SelectedGame?.Config is not null;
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
        GameEntry? match;
        // Emptying the list makes the picker clear the selection; that isn't the user leaving the game.
        reloading = true;
        try
        {
            Games.Clear();
            foreach (var game in GameLibrary.Load(ConfigFolder)) Games.Add(game);
            SelectedGame = match = Games.FirstOrDefault(g => string.Equals(g.FolderName, keep, StringComparison.OrdinalIgnoreCase));
        }
        finally { reloading = false; }
        OnPropertyChanged(nameof(HasGames));
        OnPropertyChanged(nameof(HasNoGames));
        ShowGame(match, launchAutostart);
    }

    private bool reloading;
    private string? shownFolder;

    partial void OnSelectedGameChanged(GameEntry? value) { if (!reloading) ShowGame(value, launchAutostart: true); }

    private void ShowGame(GameEntry? game, bool launchAutostart)
    {
        GameProblems = game is { Problems.Count: > 0 } ? string.Join("\n", game.Problems) : null;
        Notes.Show(game);
        Lists.Show(game);
        ShowPages(game);
        var oldApps = Apps.ToList();
        Apps.Clear();
        foreach (var app in game?.Config?.Apps.Where(a => !string.IsNullOrWhiteSpace(a.Path)) ?? []) Apps.Add(new AppButtonViewModel(app, LaunchApp));
        foreach (var failed in oldApps.Where(a => a.StartError is not null))
        {
            // The message stays with its app; once that app is changed or gone, it's out of date.
            if (Apps.FirstOrDefault(a => a.IsFor(failed.App)) is { } same) same.StartError = failed.StartError;
            else if (StatusMessage == failed.StartError) StatusMessage = null;
        }
        foreach (var name in new[] { nameof(HasPages), nameof(ShowsPageBar), nameof(PagesHint), nameof(HasGame), nameof(HasApps), nameof(WindowTitle) }) OnPropertyChanged(name);
        if (launchAutostart && game?.Config is { } config) _ = LaunchAutostartAsync(config);
    }

    /// <summary>Lists the game's pages. When the same game is re-read, pages that didn't change stay loaded, where they were.</summary>
    private void ShowPages(GameEntry? game)
    {
        // The list box picks a page itself when the selected one leaves; that isn't the user picking it.
        showingPages = true;
        try { UpdatePages(game); }
        finally { showingPages = false; }
    }

    private void UpdatePages(GameEntry? game)
    {
        if (game is null || !string.Equals(game.FolderPath, shownFolder, StringComparison.OrdinalIgnoreCase))
        {
            Pages.Clear();
            linked = null;
        }
        shownFolder = game?.FolderPath;
        var selected = SelectedPage;
        var place = selected is null ? 0 : Pages.IndexOf(selected);
        var old = Pages.Where(p => p != linked).ToList();
        var listed = game?.Config?.Pages.Where(p => GameLibrary.IsWebUrl(p.Url)).ToList() ?? [];
        var kept = new PageViewModel?[listed.Count];
        // Exact matches first, then a page that only got a new title: neither needs loading again.
        foreach (var match in new Func<PageViewModel, PageConfig, bool>[] { (o, p) => o.IsFor(p), (o, p) => o.TakeTitle(p) })
            for (var i = 0; i < listed.Count; i++)
                if (kept[i] is null && old.FirstOrDefault(o => match(o, listed[i])) is { } same)
                {
                    kept[i] = same;
                    old.Remove(same);
                }
        var wanted = listed.Select((p, i) => kept[i] ?? new PageViewModel(p.Title, new Uri(p.Url), p)).ToList();
        if (linked is not null) wanted.Add(linked);   // not in game.yaml, but still open
        // Change the list in place: a page view closes the moment its page leaves the list.
        foreach (var gone in old) Pages.Remove(gone);
        for (var i = 0; i < wanted.Count; i++)
        {
            var at = Pages.IndexOf(wanted[i]);
            if (at < 0) Pages.Insert(i, wanted[i]);
            else if (at != i) Pages.Move(at, i);
        }
        SelectedPage = selected is not null && Pages.Contains(selected) ? selected
            : Pages.ElementAtOrDefault(Math.Clamp(place, 0, Math.Max(0, Pages.Count - 1)));
    }

    private bool showingPages;
    private PageViewModel? linked;

    /// <summary>Picking a page leaves the list that was open.</summary>
    partial void OnSelectedPageChanged(PageViewModel? value) { if (!showingPages && value is not null) Lists.OpenList = null; }

    /// <summary>Opens a list's link. They all share one page, so following links doesn't pile up tabs.</summary>
    private void OpenLink(ListLink link)
    {
        if (!Uri.TryCreate(link.Url, UriKind.Absolute, out var url)) return;
        if (linked is null) Pages.Add(linked = new PageViewModel(link.Title ?? "", url) { IsLinked = true });
        else linked.GoTo(link.Title, url);
        PagesChanged();
        SelectedPage = linked;
        Lists.OpenList = null;   // also when the linked page was selected already
    }

    /// <summary>Closes the page that list links open in.</summary>
    public void CloseLinked()
    {
        if (linked is null) return;
        var wasSelected = SelectedPage == linked;
        showingPages = true;
        try
        {
            Pages.Remove(linked);
            linked = null;
            if (wasSelected) SelectedPage = Pages.FirstOrDefault();
        }
        finally { showingPages = false; }
        PagesChanged();
    }

    private void PagesChanged()
    {
        foreach (var name in new[] { nameof(HasPages), nameof(ShowsPageBar), nameof(PagesHint) }) OnPropertyChanged(name);
    }

    // ---- changing the game from the sidebar ----

    /// <summary>Makes one change the way the settings window would, then shows the result.</summary>
    private async Task Change(Func<SettingsViewModel, Task> change)
    {
        if (SelectedGame?.FolderName is not { } folder || Dialogs is null) return;
        var settings = new SettingsViewModel(settingsStore, folder) { Dialogs = Dialogs };
        // The game's folder can have gone since it was listed; never change another game instead.
        if (string.Equals(settings.SelectedGame?.FolderName, folder, StringComparison.OrdinalIgnoreCase)) await change(settings);
        if (settings.Error is { } error) StatusMessage = error;
        Reload(folder, launchAutostart: false);
    }

    /// <summary>Adds a page, suggesting the current address when a link has led somewhere that isn't listed yet.</summary>
    [RelayCommand]
    private async Task AddPage()
    {
        var before = Pages.ToList();
        var here = SelectedPage?.Current;
        var start = here is null || Pages.Any(p => !p.IsLinked && p.Url.AbsoluteUri == here.AbsoluteUri) ? null : new PageConfig { Url = here.ToString() };
        await Change(s => s.AddPageCommand.ExecuteAsync(start));
        if (Pages.Except(before).FirstOrDefault() is { } added) SelectedPage = added;
    }

    /// <summary>The settings row for a sidebar row. Equal entries are told apart by their order.</summary>
    private static TRow? RowFor<TRow, TItem>(IEnumerable<TRow> rows, IEnumerable<TItem> items, TItem item, Func<TItem, TRow, bool> isFor)
        where TRow : class where TItem : class
    {
        var same = rows.Where(r => isFor(item, r)).ToList();
        return same.Count == 0 ? null : same.ElementAtOrDefault(items.TakeWhile(i => !ReferenceEquals(i, item)).Count(i => isFor(i, same[0])));
    }

    private PageConfig? RowFor(SettingsViewModel s, PageViewModel page) => RowFor(s.Pages, Pages, page, (p, row) => p.IsFor(row));
    private AppConfig? RowFor(SettingsViewModel s, AppButtonViewModel app) => RowFor(s.Apps, Apps, app, (a, row) => a.IsFor(row));

    public Task EditPage(PageViewModel page) => Change(s => RowFor(s, page) is { } p ? s.EditPageCommand.ExecuteAsync(p) : Task.CompletedTask);

    public Task RemovePage(PageViewModel page) => Change(s => RowFor(s, page) is { } p ? s.RemovePageCommand.ExecuteAsync(p) : Task.CompletedTask);

    /// <summary>Moves a page dragged in the sidebar. The page that list links open in isn't in the file, so it stays last.</summary>
    [RelayCommand]
    private Task ReorderPages(Reorder move)
    {
        var page = (PageViewModel)move.Item;
        var listed = Pages.Where(p => !p.IsLinked).ToList();
        var to = Math.Min(move.To, listed.Count - 1);
        return page.IsLinked || to == move.From ? Task.CompletedTask
            : Change(s => Drop(s.Pages, RowFor(s, page), RowFor(s, listed[to]), s.ReorderPagesCommand));
    }

    [RelayCommand]
    private Task ReorderApps(Reorder move) =>
        Change(s => Drop(s.Apps, RowFor(s, (AppButtonViewModel)move.Item), RowFor(s, Apps[move.To]), s.ReorderAppsCommand));

    /// <summary>The settings can list more than the sidebar does, such as a page with a broken address, so places go by row.</summary>
    private static Task Drop<TRow>(IList<TRow> rows, TRow? row, TRow? target, IRelayCommand<Reorder> command) where TRow : class
    {
        int Place(TRow wanted) => rows.TakeWhile(r => !ReferenceEquals(r, wanted)).Count();
        if (row is not null && target is not null) command.Execute(new Reorder(row, Place(row), Place(target)));
        return Task.CompletedTask;
    }

    [RelayCommand]
    private Task AddApp() => Change(s => s.AddAppCommand.ExecuteAsync(null));

    public Task EditApp(AppButtonViewModel app) => Change(s => RowFor(s, app) is { } a ? s.EditAppCommand.ExecuteAsync(a) : Task.CompletedTask);

    public Task RemoveApp(AppButtonViewModel app) => Change(s => RowFor(s, app) is { } a ? s.RemoveAppCommand.ExecuteAsync(a) : Task.CompletedTask);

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

public sealed partial class PageViewModel(string name, Uri url, PageConfig? source = null) : ObservableObject
{
    [ObservableProperty] private string title = string.IsNullOrWhiteSpace(name) ? url.Host : name;
    private PageConfig? config = source;
    [ObservableProperty] private Uri url = url;

    /// <summary>The page that list links open in, which isn't one of the game's own.</summary>
    public bool IsLinked { get; init; }

    /// <summary>Raised when an open page should go somewhere else.</summary>
    public event Action<Uri>? Going;

    public void GoTo(string? name, Uri target)
    {
        Title = string.IsNullOrWhiteSpace(name) ? target.Host : name;
        Url = target;
        Going?.Invoke(target);
    }

    public bool IsFor(PageConfig page) => config is not null && page.Title == config.Title && page.Url == config.Url;

    /// <summary>Takes over a new title when that's all that changed.</summary>
    public bool TakeTitle(PageConfig page)
    {
        if (config?.Url != page.Url) return false;
        config = page;
        Title = string.IsNullOrWhiteSpace(page.Title) ? Url.Host : page.Title;
        return true;
    }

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
    public bool IsFor(AppConfig other) => other.Name == App.Name && other.Path == App.Path && other.Autostart == App.Autostart && other.Args.SequenceEqual(App.Args);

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
