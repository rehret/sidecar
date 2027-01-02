using Sidecar.Core.Notes;
using System.Collections.ObjectModel;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using CommunityToolkit.Mvvm.Messaging;
using Sidecar.App.Controls;
using Sidecar.App.Services.Dialogs;
using Sidecar.App.Services.Pictures;
using Sidecar.App.Services;
using Sidecar.App.ViewModels.Home;
using Sidecar.App.ViewModels.Lists;
using Sidecar.App.ViewModels.Messages;
using Sidecar.App.ViewModels.Notes;
using Sidecar.App.ViewModels.Reference;
using Sidecar.App.ViewModels.Search;
using Sidecar.App.ViewModels.Settings;
using Sidecar.Core.Config;
using Sidecar.Core.Extensions;
using Sidecar.Core.Lists.Goals;
using Sidecar.Core.Lists.Lookups;
using Sidecar.Core.Lists;
using Sidecar.Core.Search;

namespace Sidecar.App.ViewModels;

public sealed partial class MainViewModel : ObservableObject,
    IRecipient<ListOpened>, IRecipient<ListClosed>, IRecipient<CardOpened>, IRecipient<CardClosed>,
    IRecipient<GameSettingsChanged>, IRecipient<ListsChanged>, IRecipient<ScreenUsed>, IRecipient<NoteLinkFollowed>,
    IRecipient<LinkWanted>, IRecipient<NoteWanted>, IRecipient<PageWanted>, IRecipient<AddressWanted>
{
    private readonly SettingsStore settingsStore;
    private readonly StatusLine status;
    private readonly GamePages pages;
    private readonly GameApps apps;
    private readonly IQuestions questions;
    private readonly IFilePickers filePickers;
    private readonly Func<string?, SettingsViewModel> openSettings;

    /// <summary>The window's messages between its screens.</summary>
    private readonly IMessenger messenger;

    /// <param name="openSettings">Settings for a game, by its folder, with dialogs over this window: for the changes made from the sidebar.</param>
    public MainViewModel(NotesViewModel notes, ListsViewModel lists, ReferenceViewModel reference, HomeViewModel home, PlaySessions plays, NoticeLineViewModel notices,
        NowPlaying nowPlaying, GamePages pages, GameApps apps, StatusLine status, IMessenger messenger,
        SettingsStore settingsStore, Func<string?, SettingsViewModel> openSettings, IQuestions questions, IFilePickers filePickers, IRecycleBin recycleBin, Lazy<SteamLibrary> steam, Updates? updates = null, BrowserExtensions? extensions = null)
    {
        (Notes, Lists, Reference, Home, Plays, Notices, Updates, Extensions) = (notes, lists, reference, home, plays, notices, updates, extensions);
        (NowPlaying, this.pages, this.apps, this.status, this.messenger) = (nowPlaying, pages, apps, status, messenger);
        (this.settingsStore, this.openSettings, this.questions, this.filePickers, this.recycleBin, this.steam) = (settingsStore, openSettings, questions, filePickers, recycleBin, steam);
        status.PropertyChanged += (_, _) => OnPropertyChanged(nameof(StatusMessage));
        pages.PropertyChanged += (_, e) => { if (e.PropertyName == nameof(GamePages.Selected)) FollowSelectedPage(); };
        NowPlaying.Reloaded += () => { if (ShowsHome) Home.Refresh(); };
        NowPlaying.Reloaded += () => { if (SelectedGame is { } game) GameIcons.ReportChanged(game.FolderPath); };   // its icon file may be what changed
        messenger.RegisterAll(this);
        if (extensions is not null) extensions.Changed += ShowExtensionButtons;
        Reload();
    }

    public ObservableCollection<GameEntry> Games { get; } = [];
    public ObservableCollection<PageViewModel> Pages => pages.Pages;
    public ObservableCollection<AppButtonViewModel> Apps => apps.Apps;

    /// <summary>The open game and playthrough, as the lists screen read them last.</summary>
    public NowPlaying NowPlaying { get; }
    public NotesViewModel Notes { get; }
    public ListsViewModel Lists { get; }
    public ReferenceViewModel Reference { get; }
    public HomeViewModel Home { get; }
    public PlaySessions Plays { get; }

    /// <summary>The browser extensions, switched as the game changes; none in tests.</summary>
    public BrowserExtensions? Extensions { get; }

    /// <summary>The buttons of the open game's extensions that have a popup.</summary>
    public ObservableCollection<ExtensionButtonViewModel> ExtensionButtons { get; } = [];

    public bool HasExtensionButtons => ExtensionButtons.Count > 0;

    /// <summary>The extensions button shows once extensions run, even with none added, for the store.</summary>
    public bool HasExtensionsMenu => Extensions?.IsRunning == true;

    /// <summary>Add to Sidecar shows over an extension's store page, since the store's own button doesn't work here.</summary>
    public bool ShowsStoreAdd => ShowsPageBar && HasExtensionsMenu && SelectedPage!.StoreExtensionId is not null;

    /// <summary>A button's popup is wanted, in a small window below the extensions button.</summary>
    public event Action<ExtensionPage>? ExtensionPopupWanted;

    private void OpenExtensionPopup(ExtensionPage popup) => ExtensionPopupWanted?.Invoke(popup);

    /// <summary>Shows a page an extension opened, such as its welcome page or options, where list links open.</summary>
    public void ShowExtensionPage(Uri address)
    {
        var name = BrowserEngine.IsExtensionPage(address) ? Extensions?.FindName(address.Host) : null;
        OpenLink(new ListLink(name, address.AbsoluteUri));
    }

    /// <summary>Opens the Chrome Web Store where list links open; its extension pages get Sidecar's own Add button.</summary>
    [RelayCommand]
    private void OpenStore() => OpenLink(new ListLink("Chrome Web Store", "https://chromewebstore.google.com/category/extensions"));

    /// <summary>Adds the extension whose store page is showing, asking every game or only the open one.</summary>
    [RelayCommand]
    private async Task AddFromStorePage()
    {
        if (Extensions is null || SelectedPage?.StoreExtensionId is not { } id) return;
        if (await ExtensionGamesQuestion.AskAsync(questions, SelectedGame?.FolderName, SelectedGame?.DisplayName) is not { } chosen) return;
        StatusMessage = "Adding the extension...";
        try { StatusMessage = $"{(await Extensions.AddFromStoreAsync(id, chosen.Games)).Name} is added. Pages opened from now on use it."; }
        catch (Exception e) { StatusMessage = $"Couldn't add the extension: {e.Message}"; }
    }

    private void ShowExtensionButtons()
    {
        ExtensionButtons.Clear();
        foreach (var popup in Extensions?.ListPopups(SelectedGame?.FolderName) ?? []) ExtensionButtons.Add(new ExtensionButtonViewModel(popup, OpenExtensionPopup));
        OnPropertyChanged(nameof(HasExtensionButtons));
        OnPropertyChanged(nameof(HasExtensionsMenu));
    }
    public NoticeLineViewModel Notices { get; }

    /// <summary>Sidecar's updates; none in tests.</summary>
    public Updates? Updates { get; }

    [ObservableProperty] private GameEntry? selectedGame;
    [ObservableProperty] private string configFolder = "";
    [ObservableProperty] private string? gameProblems;
    [ObservableProperty, NotifyCanExecuteChangedFor(nameof(AddFirstGameCommand))] private string newGameName = "";

    /// <summary>Adds a game from the screen shown while there are none, without going through Settings.</summary>
    [RelayCommand(CanExecute = nameof(CanAddFirstGame))]
    private void AddFirstGame()
    {
        try
        {
            var folder = new GameEditor(ConfigFolder).CreateGame(NewGameName);
            NewGameName = "";
            Reload(selectFolder: folder, launchAutostart: false);
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException or ArgumentException) { StatusMessage = e.Message; }
    }

    private bool CanAddFirstGame() => !string.IsNullOrWhiteSpace(NewGameName);

    public bool HasGames => Games.Count > 0;
    public bool HasNoGames => Games.Count == 0;
    public bool HasPages => pages.HasPages;
    public bool HasApps => apps.HasApps;

    /// <summary>The page picked in the sidebar.</summary>
    public PageViewModel? SelectedPage
    {
        get => pages.Selected;
        set => pages.Selected = value;
    }

    /// <summary>What the line at the bottom of the window says.</summary>
    public string? StatusMessage
    {
        get => status.Message;
        set => status.Message = value;
    }

    private readonly IRecycleBin recycleBin;
    private readonly Lazy<SteamLibrary> steam;

    /// <summary>The picture Steam has for this game, if Steam has it at all.</summary>
    public string? FindSteamPicture() => SelectedGame is { } game ? steam.Value.FindWidePicture(game.DisplayName) : null;

    /// <summary>Asks for a picture file for the game, or with <paramref name="orProgram"/> a program to take its icon from.</summary>
    public Task<string?> PickPicture(string title, bool orProgram) => filePickers.PickPicture(title, orProgram);

    public string? FindSteamIcon() => SelectedGame is { } game ? steam.Value.FindIcon(game.DisplayName) : null;

    /// <summary>Takes the game's folder rather than the game in view, which may have changed while a picture was being picked.</summary>
    /// <param name="name">Which one: GamePicture.Picture or GamePicture.Icon.</param>
    public void SetPicture(string gameFolder, Func<byte[]> read, string name = GamePicture.Picture) => ChangePicture(gameFolder, () =>
    {
        var data = read();
        if (ImageSize.ReadSize(data) is not { } size) throw new ArgumentException("That isn't a picture Sidecar can show. JPEG, PNG and WebP work.");
        if (size.Width * size.Height > ImageSize.MostPixels) throw new ArgumentException($"That picture is too large ({size.Width} by {size.Height}).");
        GamePicture.Set(gameFolder, name == GamePicture.Icon ? ImageSize.ShrinkToFit(data, 64) : data, recycleBin, name);   // the switcher opens every game's
    });

    public void RemovePicture(string gameFolder, string name = GamePicture.Picture) => ChangePicture(gameFolder, () => GamePicture.Remove(gameFolder, recycleBin, name));

    private void ChangePicture(string gameFolder, Action change)
    {
        try { change(); }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException or ArgumentException or OperationCanceledException or System.ComponentModel.Win32Exception) { StatusMessage = e.Message; }
        GameIcons.ReportChanged(gameFolder);
        Home.Refresh();
    }

    private bool atHome = true;

    /// <summary>A pinned card has no page of its own to come back to.</summary>
    private bool HasPageBehind => SelectedPage is { IsCard: false };

    /// <summary>The center shows the game's home, a list, its reference material, or a page.</summary>
    public bool ShowsHome => atHome && HasGame && !Lists.IsListOpen && !Reference.IsOpen;
    public bool ShowsPage => !ShowsHome && !Lists.IsListOpen && !Reference.IsOpen;
    public bool ShowsPageBar => ShowsPage && SelectedPage is not null;
    public bool AsksPage => ShowsPageBar && SelectedPage!.Check is { IsFinding: true };
    public bool ShowsClose => ShowsPageBar && SelectedPage!.IsLinked;
    public bool CanFixPage => ShowsPageBar && SelectedPage!.Check is { IsFinding: false };

    private void CenterChanged()
    {
        foreach (var name in new[] { nameof(ShowsHome), nameof(ShowsPage), nameof(ShowsPageBar), nameof(AsksPage), nameof(CanFixPage), nameof(ShowsClose), nameof(PagesHint) }) OnPropertyChanged(name);
    }

    /// <summary>Goes to the game's home. Pages that were opened stay loaded.</summary>
    [RelayCommand]
    public void GoHome()
    {
        atHome = true;
        Lists.OpenList = null;
        Reference.Close();
        Home.Arrive();
        CenterChanged();
    }

    /// <summary>Shows the page that's selected, from home or a list.</summary>
    public void ShowPage()
    {
        if (SelectedPage is not { } page) return;
        if (page.IsCard)
        {
            if (!Reference.OpenCard(page.CardId!)) StatusMessage = $"The card for \"{page.Title}\" isn't in this game's reference material anymore.";
            CenterChanged();
            return;
        }
        atHome = false;
        Lists.OpenList = null;
        Reference.Close();
        CenterChanged();
        Used(page);
    }

    /// <summary>Goes to the game's reference material: back to what's open there, or from it to all of it.</summary>
    [RelayCommand]
    private void GoReference() => Reference.Arrive();

    // ---- what the screens tell the window ----

    public void Receive(ListOpened message)
    {
        atHome = false;
        Reference.Close();
        Used();
        CenterChanged();
    }

    public void Receive(ListClosed message)
    {
        if (!HasPageBehind) atHome = true;   // there's no page behind the list to come back to
        CenterChanged();
    }

    public void Receive(CardOpened message)
    {
        Lists.OpenList = null;
        atHome = false;
        CenterChanged();
    }

    public void Receive(CardClosed message)
    {
        if (!HasPageBehind && !Lists.IsListOpen) atHome = true;
        CenterChanged();
    }

    public void Receive(GameSettingsChanged message) => Reload(SelectedGame?.FolderName, launchAutostart: false);

    public void Receive(ListsChanged message)
    {
        Notices.ChangedBy(Lists);
        Used();
    }

    public void Receive(ScreenUsed message) => Used();

    public void Receive(NoteLinkFollowed message) => _ = FollowLink(message.Text, message.Line);

    public void Receive(LinkWanted message) => OpenLink(message.Link);

    public void Receive(NoteWanted message)
    {
        if (Notes.Notes.FirstOrDefault(n => string.Equals(n.Path, message.Path, StringComparison.OrdinalIgnoreCase)) is not { } note) return;
        OpenNote(note);
        if (message.Line is { } line) Notes.GoToLine(line);
    }

    public void Receive(PageWanted message) => OpenPage(message.Page);

    public void Receive(AddressWanted message) => OpenAddress(message.Title, message.Address, message.Home);

    // ---- searching everything ----

    public SearchViewModel NewSearch() => new(Games.OrderByDescending(g => g == SelectedGame).Select(g => new SearchGame(g, Lists.PlaythroughIn(g))).ToList(), SelectedGame?.FolderName, name => Lists.Look.AtSites(name), OpenFound);

    /// <summary>Goes to what was found. Its game's apps don't start: looking something up isn't picking a game to play.</summary>
    public void OpenFound(SearchItem item)
    {
        if (!string.Equals(SelectedGame?.FolderName, item.Game, StringComparison.OrdinalIgnoreCase))
        {
            if (Games.FirstOrDefault(g => string.Equals(g.FolderName, item.Game, StringComparison.OrdinalIgnoreCase)) is not { } game) return;
            lookingUp = true;
            try { SelectedGame = game; }
            finally { lookingUp = false; }
        }
        switch (item.Kind)
        {
            case SearchKind.Picture or SearchKind.Table or SearchKind.Text or SearchKind.File:
                Reference.OpenFile(item.File!, item.At);
                break;
            case SearchKind.WebPage:
                Reference.OpenFound(item.IsWhole ? item.Text : item.Context, item.Url!, !item.IsWhole);
                break;
            case SearchKind.Page:
                if (Pages.FirstOrDefault(p => !p.IsLinked && p.Url.AbsoluteUri == new Uri(item.Url!).AbsoluteUri) is { } page) OpenPage(page);
                else OpenLink(new ListLink(item.Text, item.Url!));
                break;
            case SearchKind.Note:
                if (Notes.Notes.FirstOrDefault(n => string.Equals(n.Path, item.File, StringComparison.OrdinalIgnoreCase)) is not { } note) break;
                OpenNote(note);
                if (item.At is { } line) Notes.GoToLine(line);
                break;
            case SearchKind.List or SearchKind.Entry or SearchKind.Need:
                if (Lists.Playthrough.Goals.FirstOrDefault(g => g.List.Definition.File == item.File && g.Definition.Title == item.Entry) is { } goal) Lists.OpenGoal(goal);
                else Lists.ShowList(item.File!, item.Entry);
                break;
            case SearchKind.Site:
                OpenLink(new ListLink(item.Context, item.Url!));
                break;
            case SearchKind.Journal:
                GoHome();
                Home.ShowAllEarlierCommand.Execute(null);
                break;
        }
    }

    private bool lookingUp;

    /// <summary>Shows a sidebar page beside what's open in Reference: its card, if it's one of Reference's, or else the website for a while.</summary>
    public void AddToPanes(PageViewModel page)
    {
        if (page.CardId is { } id && Reference.FindItem(id) is { } card) Reference.AddToView(card);
        else if (!page.IsCard) Reference.AddSidebarPage(page.Title, page.Current);
    }

    public void OpenPage(PageViewModel page)
    {
        if (SelectedPage == page) ShowPage(); else SelectedPage = page;
    }

    /// <summary>Opens an address in the game's page it was reached from, if that's still there, else where list links open.</summary>
    /// <param name="home">That page's own address.</param>
    public void OpenAddress(string? title, string address, string? home)
    {
        if (!Uri.TryCreate(address, UriKind.Absolute, out var url)) return;
        var listed = Pages.Where(p => !p.IsLinked).ToList();
        // Its own address says which page it was, then its name: either can have been changed since.
        if ((listed.FirstOrDefault(p => p.Url.AbsoluteUri == home && p.Title == title) ?? listed.FirstOrDefault(p => p.Url.AbsoluteUri == home)
            ?? listed.FirstOrDefault(p => p.Title == title && p.Url.Host == url.Host)) is not { } page)
        {
            OpenLink(new ListLink(title, address));
            return;
        }
        page.OpenAt(url);
        OpenPage(page);
    }

    /// <summary>Raised when a note should come into view beside home.</summary>
    public event Action? SideWanted;

    public void OpenNote(NoteItem note)
    {
        Notes.SelectedNote = note;
        SideWanted?.Invoke();
        Used();
    }

    /// <summary>Goes where a link in the open note leads.</summary>
    /// <param name="line">The line it's on, to come back to.</param>
    private async Task FollowLink(string text, int line)
    {
        Notes.Flush();
        Lists.Reload();   // a note or card made a moment ago counts too
        if (text.StartsWith('#') && Lists.Map.Targets.Resolve(text) is null)
        {
            if (Notes.Typed?.LineOf(text[1..]) is { } there) Notes.GoToLine(there);
            else StatusMessage = $"This note has no heading \"{text[1..].Trim()}\".";
            return;
        }
        if (Lists.Map.Targets.Resolve(text) is { } match)
        {
            switch (match.Target.Kind)
            {
                case NoteTargetKind.Note:
                    Notes.Follow(match.Target.Where, match.Heading is { } heading ? Lists.Map.Note(match.Target.Where)?.LineOf(heading) : null, line);
                    break;
                case NoteTargetKind.Card:
                    if (Lists.Cards.FirstOrDefault(c => NoteTargets.Of(c) == match.Target) is { } card) Reference.OpenOwnPage(card);
                    break;
                case NoteTargetKind.Goal:
                    if (Lists.Playthrough.Goals.FirstOrDefault(g => NoteTargets.Of(g.List.Definition, g.Definition) == match.Target) is { } goal) Lists.OpenGoal(goal);
                    break;
            }
            return;
        }
        if (NoteTargets.Asked(text) is { } asked)
        {
            StatusMessage = asked.Kind == NoteTargetKind.Card ? $"There's nothing called \"{asked.Name}\" in this game's reference material." : $"This playthrough has no goal called \"{asked.Name}\".";
            return;
        }
        var title = text.Split('#')[0].Trim();
        var game = SelectedGame;
        if (await questions.Confirm("New note", $"Nothing is called \"{title}\" yet. Make a note with that name?", "Make note") && SelectedGame == game) Notes.CreateFrom(title, line);
    }

    /// <summary>Notes that the game is being played: something other than home was opened or changed.</summary>
    private void Used(PageViewModel? page = null)
    {
        if (Lists.Key is { } key && Plays.RecordUse(key, page?.Title, page?.Current.AbsoluteUri, page?.Url.AbsoluteUri) && ShowsHome) Home.Refresh();
    }

    private void OnPageMoved(object? sender, System.ComponentModel.PropertyChangedEventArgs e)
    {
        if (e.PropertyName == nameof(PageViewModel.StoreExtensionId)) OnPropertyChanged(nameof(ShowsStoreAdd));
        if (e.PropertyName == nameof(PageViewModel.Current) && ShowsPage && SelectedPage is { } page && page == sender) Used(page);
    }
    public string WindowTitle => SelectedGame is null ? "Sidecar" : $"{SelectedGame.DisplayName} - Sidecar";

    /// <summary>What to say where the pages would be, when there are none to show.</summary>
    public string? PagesHint => HasPages || HasNoGames || ShowsHome ? null
        : SelectedGame is null ? "Pick a game to get started."
        : SelectedGame is UnreadableGame ? "This game's settings couldn't be read."
        : "No pages for this game yet. Add one with + in the sidebar.";
    public bool HasGame => SelectedGame is ReadableGame;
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

    partial void OnSelectedGameChanged(GameEntry? value) { if (!reloading) ShowGame(value, launchAutostart: !lookingUp); }

    private void ShowGame(GameEntry? game, bool launchAutostart)
    {
        if (!string.Equals(game?.FolderPath, shownFolder, StringComparison.OrdinalIgnoreCase)) atHome = true;
        GameProblems = game is { Problems.Count: > 0 } ? string.Join("\n", game.Problems) : null;
        Notes.Show(game);
        Reference.Show(game);   // before the lists, which tell it to read again
        Lists.Show(game);
        // Before the pages, which wait for it, so none loads with another game's extensions.
        _ = Extensions?.SwitchToAsync(game?.FolderName);
        ShowExtensionButtons();
        ShowPages(game);
        apps.Show(game);
        foreach (var name in new[] { nameof(HasPages), nameof(ShowsPageBar), nameof(PagesHint), nameof(HasGame), nameof(HasApps), nameof(WindowTitle) }) OnPropertyChanged(name);
        if (!HasPageBehind && !Lists.IsListOpen && !Reference.IsOpen) atHome = true;
        CenterChanged();
        if (ShowsHome) Home.Refresh();
        if (launchAutostart && game is ReadableGame { Config: var config }) _ = apps.LaunchAutostartAsync(config);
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
        // No page is opened until it's asked for, so a game starts with none selected.
        var selected = string.Equals(game?.FolderPath, shownFolder, StringComparison.OrdinalIgnoreCase) ? SelectedPage : null;
        shownFolder = game?.FolderPath;
        var place = selected is null ? 0 : Pages.IndexOf(selected);
        var old = Pages.Where(p => p != linked).ToList();
        var listed = (game as ReadableGame)?.Config.Pages.Where(p => GameLibrary.IsWebUrl(p.Url) || p is { Card: not null, Url: "" }).ToList() ?? [];
        var kept = new PageViewModel?[listed.Count];
        // Exact matches first, then a page that only got a new title: neither needs loading again.
        foreach (var match in new Func<PageViewModel, PageConfig, bool>[] { (o, p) => o.IsFor(p), (o, p) => o.TakeTitle(p) })
            for (var i = 0; i < listed.Count; i++)
                if (kept[i] is null && old.FirstOrDefault(o => match(o, listed[i])) is { } same)
                {
                    kept[i] = same;
                    old.Remove(same);
                }
        var wanted = listed.Select((p, i) => kept[i] ?? new PageViewModel(p.Title, new Uri(p.Url.Length == 0 ? "about:blank" : p.Url), p)).ToList();
        if (linked is not null) wanted.Add(linked);   // not in game.yaml, but still open
        // Change the list in place: a page view closes the moment its page leaves the list.
        foreach (var gone in old) Pages.Remove(gone);
        for (var i = 0; i < wanted.Count; i++)
        {
            var at = Pages.IndexOf(wanted[i]);
            if (at < 0) Pages.Insert(i, wanted[i]);
            else if (at != i) Pages.Move(at, i);
        }
        SelectedPage = selected is null ? null : Pages.Contains(selected) ? selected
            : Pages.ElementAtOrDefault(Math.Clamp(place, 0, Math.Max(0, Pages.Count - 1)));
    }

    private bool showingPages;
    private PageViewModel? linked;

    private PageViewModel? followedPage;   // the selected page, whose moves count as playing

    private void FollowSelectedPage()
    {
        if (followedPage is not null) followedPage.PropertyChanged -= OnPageMoved;
        followedPage = SelectedPage;
        if (followedPage is not null) followedPage.PropertyChanged += OnPageMoved;
        OnPropertyChanged(nameof(SelectedPage));
    }

    /// <summary>
    /// Picking a page leaves home, or the list that was open. Only once everyone knows which page it is:
    /// coming into view with the old one still selected would load that one too.
    /// </summary>
    protected override void OnPropertyChanged(System.ComponentModel.PropertyChangedEventArgs e)
    {
        base.OnPropertyChanged(e);
        if (e.PropertyName is nameof(ShowsPageBar) or nameof(HasExtensionsMenu)) OnPropertyChanged(nameof(ShowsStoreAdd));
        if (e.PropertyName != nameof(SelectedPage) || showingPages) return;
        if (SelectedPage is null) GoHome(); else ShowPage();
    }

    /// <summary>After the settings window: what's kept per game follows renamed games and drops deleted ones.</summary>
    public void FollowSettings(SettingsViewModel settings, string configBefore)
    {
        Plays.FollowRenamedGames(settings.FinalFolder);
        Extensions?.FollowRenamedGames(settings.FinalFolder);
        settings.Extensions?.Close();
        Lists.Chosen = Lists.Chosen.GroupBy(c => settings.FinalFolder(c.Key)!).ToDictionary(g => g.Key, g => g.Last().Value);
        Reference.SectionsOf = new(Reference.SectionsOf.GroupBy(c => settings.FinalFolder(c.Key)!).ToDictionary(g => g.Key, g => g.Last().Value), StringComparer.OrdinalIgnoreCase);
        Lists.NoLookup = new(Lists.NoLookup.Select(f => settings.FinalFolder(f)!), StringComparer.OrdinalIgnoreCase);
        var games = GameLibrary.GamesFolder(configBefore);
        // With another config folder, or one that can't be reached now, missing doesn't mean deleted.
        if (settings.ConfigFolder == configBefore && Directory.Exists(games))
            Plays.KeepExisting((game, playthrough) => Path.Combine(games, game) is var path && Directory.Exists(path)
                && ListFiles.Playthroughs(path).Any(p => string.Equals(p.Folder, playthrough, StringComparison.OrdinalIgnoreCase)));
    }

    /// <summary>Opens a list's link. They all share one page, so following links doesn't pile up tabs.</summary>
    private void OpenLink(ListLink link) => OpenLink(new OpenedLink(link));

    private void OpenLink(OpenedLink opened)
    {
        var link = opened.Link;
        if (!Uri.TryCreate(link.Url, UriKind.Absolute, out var url)) return;
        if (linked is null) Pages.Add(linked = new PageViewModel(link.Title ?? "", url) { IsLinked = true });
        else linked.GoTo(link.Title, url);
        linked.Check = PageCheckViewModel.For(opened, Lists);
        if (linked.Check is { } check) check.PropertyChanged += (_, _) => PagesChanged();
        PagesChanged();
        OpenPage(linked);
    }

    /// <summary>Closes the page that list links open in.</summary>
    [RelayCommand]
    public void CloseLinked()
    {
        if (linked is null) return;
        var wasSelected = SelectedPage == linked;
        showingPages = true;
        try
        {
            Pages.Remove(linked);
            linked = null;
            if (wasSelected) SelectedPage = null;
        }
        finally { showingPages = false; }
        if (wasSelected && !Lists.IsListOpen && !Reference.IsOpen) GoHome();
        PagesChanged();
    }

    private void PagesChanged()
    {
        foreach (var name in new[] { nameof(HasPages), nameof(ShowsPageBar), nameof(AsksPage), nameof(CanFixPage), nameof(ShowsClose), nameof(PagesHint) }) OnPropertyChanged(name);
    }

    // ---- changing the game from the sidebar ----

    /// <summary>Makes one change the way the settings window would, then shows the result.</summary>
    private async Task Change(Func<SettingsViewModel, Task> change)
    {
        if (SelectedGame?.FolderName is not { } folder) return;
        var settings = openSettings(folder);
        // The game's folder can have gone since it was listed; never change another game instead.
        if (string.Equals(settings.SelectedGame?.FolderName, folder, StringComparison.OrdinalIgnoreCase)) await change(settings);
        if (settings.Error is { } error) StatusMessage = error;
        settings.Extensions?.Close();
        Reload(folder, launchAutostart: false);
    }

    /// <summary>Adds a page, suggesting the current address when a link has led somewhere that isn't listed yet.</summary>
    [RelayCommand]
    private async Task AddPage()
    {
        var before = Pages.ToList();
        var here = ShowsPage ? SelectedPage?.Current : null;
        var start = here is null || Pages.Any(p => !p.IsLinked && p.Url.AbsoluteUri == here.AbsoluteUri) ? null : new PageConfig { Url = here.ToString() };
        await Change(s => s.AddPageCommand.ExecuteAsync(start));
        if (Pages.Except(before).FirstOrDefault() is { } added) SelectedPage = added;
    }

    /// <summary>Keeps the page that list links open in among the game's own.</summary>
    public async Task KeepLinked(PageViewModel page)
    {
        var before = Pages.ToList();
        await Change(s => s.AddPageCommand.ExecuteAsync(new PageConfig { Title = page.Title, Url = page.Current.AbsoluteUri }));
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

    [RelayCommand]
    private void DismissStatus() => StatusMessage = null;
}

public sealed partial class PageViewModel(string name, Uri url, PageConfig? source = null) : ObservableObject
{
    [ObservableProperty] private string title = string.IsNullOrWhiteSpace(name) ? url.Host : name;
    private PageConfig? config = source;
    public PageConfig? Config => config;

    /// <summary>The reference card that's pinned here.</summary>
    public string? CardId => config?.Card;
    /// <summary>The card is all there is to it: it has no web page.</summary>
    public bool IsCard => config is { Card: not null, Url: "" };
    public string Tip => IsCard ? Title : Url.ToString();

    /// <summary>The page's own address. Compared as text: to a Uri, two places on one page (#a and #b) are the same.</summary>
    public Uri Url
    {
        get;
        private set
        {
            if (field.AbsoluteUri == value.AbsoluteUri) return;
            field = value;
            OnPropertyChanged();
        }
    } = url;

    /// <summary>The page that list links open in, which isn't one of the game's own.</summary>
    public bool IsLinked { get; init; }

    /// <summary>The question whether it's the right page, for one that was found by name.</summary>
    [ObservableProperty] private PageCheckViewModel? check;

    /// <summary>Raised when an open page should go somewhere else.</summary>
    public event Action<Uri>? Going;

    public void GoTo(string? name, Uri target)
    {
        Title = string.IsNullOrWhiteSpace(name) ? target.Host : name;
        Url = target;
        Go(target);
    }

    /// <summary>Goes somewhere else than the page's own address, also before it has been opened.</summary>
    public void OpenAt(Uri target)
    {
        if (Current.AbsoluteUri != target.AbsoluteUri) Go(target);
    }

    private void Go(Uri target)
    {
        Current = target;
        Going?.Invoke(target);
    }

    public bool IsFor(PageConfig page) => config is not null && page.Title == config.Title && page.Url == config.Url && page.Card == config.Card;

    /// <summary>Takes over a new title when that's all that changed.</summary>
    public bool TakeTitle(PageConfig page)
    {
        if (config?.Url != page.Url || IsCard && config.Card != page.Card) return false;
        config = page;
        Title = string.IsNullOrWhiteSpace(page.Title) ? Url.Host : page.Title;
        return true;
    }

    /// <summary>Where the page is now, which following links moves away from Url.</summary>
    public Uri Current
    {
        get;
        set
        {
            if (field.AbsoluteUri == value.AbsoluteUri) return;
            field = value;
            OnPropertyChanged();
            OnPropertyChanged(nameof(Address));
            OnPropertyChanged(nameof(StoreExtensionId));
        }
    } = url;

    /// <summary>The extension's id when this is its page in the Chrome Web Store, whose own Add button doesn't work in Sidecar.</summary>
    public string? StoreExtensionId => StoreLink.ReadId(Current.AbsoluteUri);
    /// <summary>The site's own icon, once it's known.</summary>
    [ObservableProperty, NotifyPropertyChangedFor(nameof(ShowsGlobe)), NotifyPropertyChangedFor(nameof(ShowsIcon))] private Avalonia.Media.Imaging.Bitmap? icon;
    public bool ShowsIcon => Icon is not null && !IsLinked;
    public bool ShowsGlobe => Icon is null && !IsLinked && !IsCard;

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
