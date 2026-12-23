using System.Collections.ObjectModel;
using System.Text.RegularExpressions;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using CommunityToolkit.Mvvm.Messaging;
using Sidecar.App.Services;
using Sidecar.App.Services.Dialogs;
using Sidecar.App.ViewModels.Messages;
using Sidecar.App.ViewModels.Settings;
using Sidecar.Core.Config;
using Sidecar.Core.IO;
using Sidecar.Core.Lists;
using Sidecar.Core.Lists.Goals;
using Sidecar.Core.Lists.Lookups;
using Sidecar.Core.Lists.Needs;
using Sidecar.Core.Lists.Tracking;
using Sidecar.Core.Notes;
using Sidecar.Core.Reference;
using Sidecar.Core.Yaml;

namespace Sidecar.App.ViewModels.Lists;

/// <summary>
/// The game's lists: the sidebar section, the panel with what's still needed, and the list that's open.
/// Every change is written right away, then everything is read again and the rows are updated in place.
/// </summary>
public sealed partial class ListsViewModel : ObservableObject, ITellsWhatHappened, IDisposable,
    IRecipient<ListWanted>, IRecipient<GoalStartWanted>, IRecipient<IncludeWanted>, IRecipient<CardsChanged>
{
    private readonly NowPlaying nowPlaying;
    private readonly StatusLine status;
    private readonly IMessenger messenger;
    private readonly IRecycleBin recycleBin;
    private readonly Func<DateTime> clock;
    private readonly Dictionary<string, GoalId> focusOf = new(StringComparer.OrdinalIgnoreCase);
    private Dictionary<string, string> chosen = new(StringComparer.OrdinalIgnoreCase);
    private FolderWatcher? watcher;
    private ReadableGame? game;
    private bool loading;
    private Action? undo;
    private string? shownFor;   // the playthrough the rows, the strip and the form belong to

    /// <param name="nowPlaying">Where what's read here is shown to the other screens.</param>
    /// <param name="status">The line at the bottom of the window, for what went wrong.</param>
    /// <param name="messenger">The window's messages: what this asks of the others, and what they ask of it.</param>
    /// <param name="desktop">The clipboard, and the programs outside Sidecar that open web pages and files.</param>
    /// <param name="layout">The window as it was left: the playthrough last used in each game, and the games whose offer to look names up was turned down.</param>
    public ListsViewModel(NowPlaying nowPlaying, StatusLine status, IMessenger messenger, IRecycleBin recycleBin, Func<DateTime> clock,
        IDesktop desktop, IQuestions questions, IGoalDialogs goalDialogs, ISettingsDialogs settingsDialogs, WindowLayout layout)
    {
        (this.nowPlaying, this.status, this.messenger, this.recycleBin, this.clock) = (nowPlaying, status, messenger, recycleBin, clock);
        (this.desktop, Questions, GoalDialogs, this.settingsDialogs) = (desktop, questions, goalDialogs, settingsDialogs);
        Chosen = layout.Playthroughs ?? new Dictionary<string, string>();
        NoLookup = new(layout.NoLookup ?? [], StringComparer.OrdinalIgnoreCase);
        messenger.RegisterAll(this);
    }

    private readonly IDesktop desktop;
    private readonly ISettingsDialogs settingsDialogs;
    public IQuestions Questions { get; }
    public IGoalDialogs GoalDialogs { get; }

    public string? PlaythroughFolder => ChosenFolder?.Folder;

    /// <summary>The playthrough in use, for the record of when it was played.</summary>
    public string? Key => OpenNow?.Key;

    /// <summary>The open game and playthrough, when both are chosen.</summary>
    private OpenPlaythrough? OpenNow => game is null || ChosenFolder is null ? null : new(game, ChosenFolder);

    /// <summary>The open game. Only for use inside a change, where a game is open.</summary>
    private ReadableGame RequireGame() => game ?? throw new InvalidOperationException("No game is open.");

    /// <summary>The open playthrough. Only for use inside a change, where one is open.</summary>
    private OpenPlaythrough RequireOpen() => OpenNow ?? throw new InvalidOperationException("No playthrough is open.");

    /// <summary>The chosen playthrough as it was read last.</summary>
    public Playthrough Playthrough => nowPlaying.Playthrough;

    /// <summary>Every list in the game, for what holds in all playthroughs: which needs there are, and their kind.</summary>
    public Playthrough Everywhere { get; private set; } = NowPlaying.Empty;

    /// <summary>The game's reference material, which goals can be connected to.</summary>
    public IReadOnlyList<ReferenceItem> Cards => nowPlaying.Cards;

    public ObservableCollection<PlaythroughFolder> Playthroughs { get; } = [];
    public ObservableCollection<ListItemViewModel> Lists { get; } = [];
    public ObservableCollection<OpenGoalViewModel> Ready { get; } = [];
    public ObservableCollection<NeedRowViewModel> Needs { get; } = [];
    public ObservableCollection<OpenGoalViewModel> Plain { get; } = [];
    public ObservableCollection<NeedRowViewModel> Nice { get; } = [];
    public bool HasNice => Nice.Count > 0;

    /// <summary>Goals for later, offered when nothing is being worked on.</summary>
    public ObservableCollection<StartRowViewModel> Startable { get; } = [];
    public bool IsIdle => Playthrough.IsIdle();
    public ObservableCollection<FocusChoice> FocusChoices { get; } = [];
    /// <summary>The links of the entry the panel is narrowed to. Not once it's ready or without needs: then its title is there to click.</summary>
    public ObservableCollection<LinkChipViewModel> FocusLinks { get; } = [];
    public bool HasFocusLinks => FocusLinks.Count > 0;

    [ObservableProperty] private PlaythroughFolder? chosenFolder;
    [ObservableProperty, NotifyPropertyChangedFor(nameof(IsFocused))] private FocusChoice? focus;
    [ObservableProperty, NotifyPropertyChangedFor(nameof(IsListOpen))] private ListScreenViewModel? openList;
    [ObservableProperty, NotifyPropertyChangedFor(nameof(CanAddNeed))] private NeedFormViewModel? form;
    [ObservableProperty] private string? notice;
    [ObservableProperty] private bool canUndo;
    [ObservableProperty] private string? problem;

    /// <summary>What's known about finding pages by name.</summary>
    public LookUps Look => nowPlaying.Look;
    private IReadOnlyList<LookupConfig> sites = [];     // as the file has them
    private IReadOnlyList<LookupConfig> lookups = [];   // the ones that work, by the names of their links

    /// <summary>Games, by folder, whose offer to look names up was turned down.</summary>
    public HashSet<string> NoLookup { get; set; } = new(StringComparer.OrdinalIgnoreCase);

    /// <summary>An address to look names up by, going by the links that are there.</summary>
    public bool HasLookups => lookups.Count > 0;
    public string? OfferedLookup => game is null || lookups.Count > 0 || NoLookup.Contains(game.FolderName) ? null : LookUps.Detect(Everywhere.Lists.Select(list => list.Definition));

    /// <summary>Opens a card's own page.</summary>
    public void OpenCard(string id) => messenger.Send(new CardWanted(id));

    /// <summary>The playthrough last used in each game, by folder, to come back to.</summary>
    public IReadOnlyDictionary<string, string> Chosen
    {
        get => new Dictionary<string, string>(chosen);
        set => chosen = new Dictionary<string, string>(value, StringComparer.OrdinalIgnoreCase);
    }

    public bool HasSeveral => Playthroughs.Count > 1;
    public bool IsListOpen => OpenList is not null;
    public bool IsFocused => Focus?.Id is not null;

    /// <summary>The panel stays away until there's an entry to show, or something it has to say.</summary>
    public bool HasPanel => Playthrough.Goals.Count > 0 || Problem is not null;
    public string Heading => UsesNeeds ? "Still needed" : "Still open";
    public bool UsesNeeds => Playthrough.Goals.Any(goal => goal.Definition.Needs.Count > 0);
    public bool CanFocus => FocusChoices.Count > 2;
    public bool NothingOpen => Ready.Count + Needs.Count + Plain.Count + Nice.Count == 0 && !IsIdle && Problem is null;
    public bool CanAddNeed => Form is null && UsesNeeds && Playthrough.ActiveGoals.Any() && Playthrough.Progress.Readable;

    // ---- reading ----

    public void Show(GameEntry? entry)
    {
        // A game whose game.yaml can't be read shows as no game.
        var shown = entry as ReadableGame;
        var same = shown is not null && string.Equals(shown.FolderPath, game?.FolderPath, StringComparison.OrdinalIgnoreCase);
        game = shown;
        if (!same)
            OpenList = null;
        if (!same || watcher is null)
        {
            watcher?.Dispose();
            watcher = entry is null ? null : FolderWatcher.Start(entry.FolderPath, Reload, e => status.Message = $"Won't notice lists changed outside Sidecar: {e}");
        }
        Reload();
    }

    /// <summary>Lets go of the game's folder, so the settings window can rename or delete it. Show() picks up again.</summary>
    public void Detach()
    {
        watcher?.Dispose();
        watcher = null;
    }

    public void Reload()
    {
        // What can't be read keeps showing as it was read before.
        var (cards, look, playthrough, map) = (Cards, Look, Playthrough, Map);
        loading = true;
        try
        {
            var found = game is null ? [] : ListFiles.Playthroughs(game.FolderPath);
            if (!found.SequenceEqual(Playthroughs))
            {
                ChosenFolder = null;
                Playthroughs.Clear();
                foreach (var p in found) Playthroughs.Add(p);
            }
            ChosenFolder = game is null ? null : InUse(game, Playthroughs);
            cards = game is null ? [] : new ReferenceFiles(game.FolderPath, recycleBin).Load().Items;
            sites = game is not null && GameLibrary.LoadGame(game.FolderPath) is ReadableGame read ? read.Config.Lookup : [];
            lookups = LookupSites.Usable(sites).Where(s => LookupConfig.IsUsable(s.Url)).ToList();
            look = new LookUps(lookups, game is null ? [] : new TermFile(game.FolderPath).Load().Terms);
            Everywhere = game is null ? NowPlaying.Empty : new Playthrough(ListFiles.AllLists(game.FolderPath), NowPlaying.Empty.Progress);
            playthrough = OpenNow?.LoadPlaythrough(cards) ?? NowPlaying.Empty;
            map = game is null ? NoteMap.Empty : MapOf(game, cards, playthrough);
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException)
        {
            status.Message = $"Couldn't read this game's lists: {e.Message}";
        }
        finally
        {
            loading = false;
            nowPlaying.Show(game, Playthroughs, ChosenFolder, playthrough, cards, look, map);
        }
        ShowAll();
        nowPlaying.ReportReloaded();
    }

    private PlaythroughFolder? InUse(GameEntry of, IReadOnlyCollection<PlaythroughFolder> among)
    {
        var wanted = chosen.GetValueOrDefault(of.FolderName);
        return among.FirstOrDefault(p => string.Equals(p.Folder, wanted, StringComparison.OrdinalIgnoreCase))
            ?? among.FirstOrDefault(p => string.Equals(p.Folder, ListFiles.MainPlaythrough, StringComparison.OrdinalIgnoreCase)) ?? among.FirstOrDefault();
    }

    /// <summary>The folder of the playthrough last used in a game, whichever game is open.</summary>
    public string PlaythroughIn(GameEntry of)
    {
        try { return InUse(of, ListFiles.Playthroughs(of.FolderPath).ToList())?.Folder ?? ListFiles.MainPlaythrough; }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException) { return ListFiles.MainPlaythrough; }
    }

    private void ShowAll()
    {
        if (shownFor != FocusKey)
        {
            // Another playthrough, whatever led here: nothing said or half-typed for the last one may reach it.
            shownFor = FocusKey;
            ClearNotice();
            Form = null;
            ClearRows();
        }
        Problem = Playthrough.DescribeProblems();
        var open = Playthrough.ActiveGoals.ToList();   // in the order of their lists
        Rows.Sync(Lists, Playthrough.Lists, (r, l) => r.List.Definition.Path == l.Definition.Path, l => new ListItemViewModel(this, l), (r, l) => r.Update(l, open.Count(o => o.List == l)));
        MarkOpen();
        Form?.Offer(OpenChoices());

        var choices = Names.InOrder(open, o => o.Definition.Title).Select(o => new FocusChoice(o.Id, "Only: " + o.Definition.Title, NameIfSeveral(o.List))).Prepend(new FocusChoice(null, Playthrough.Lists.Count > 1 ? "From every list" : "Everything")).ToList();   // an empty list shows needs that aren't its own
        loading = true;
        try
        {
            if (!choices.SequenceEqual(FocusChoices))
            {
                Focus = null;
                FocusChoices.Clear();
                foreach (var c in choices) FocusChoices.Add(c);
            }
            var wanted = FocusKey is { } key && focusOf.TryGetValue(key, out var kept) ? kept : (GoalId?)null;
            Focus = choices.FirstOrDefault(c => c.Id == wanted) ?? choices[0];
        }
        finally { loading = false; }

        var focused = open.Where(o => o.Id == Focus!.Id).SelectMany(o => o.GetAllIncludes().Prepend(o)).Select(g => g.Id).ToHashSet();
        var shown = open.Where(o => !IsFocused || focused.Contains(o.Id)).ToList();
        SyncGoals(Ready, shown.Where(o => o.IsReady()).ToList());
        SyncGoals(Plain, shown.Where(o => o.RequiredItems.Count == 0 && o.CanFinish() && !o.IsReady()).ToList());
        var focusedGoal = Focus?.Id is { } id ? Playthrough.FindGoal(id) : null;
        var needs = Focus?.Id is null ? Playthrough.GetShortfalls() : focusedGoal?.GetShortfalls() ?? [];
        var nice = Focus?.Id is null ? Playthrough.GetOptionalShortfalls() : focusedGoal?.GetOptionalShortfalls() ?? [];
        Rows.Sync(Needs, needs.OrderBy(n => n.Met).ToList(), (r, n) => r.Need == n.Item, n => new NeedRowViewModel(this, n), (r, n) => r.Update(n));
        Rows.Sync(Nice, nice.OrderBy(n => n.Met).ToList(), (r, n) => r.Need == n.Item, n => new NeedRowViewModel(this, n), (r, n) => r.Update(n));
        var later = open.Count > 0 ? [] : Playthrough.UnfinishedGoals.ToList();
        Rows.Keep(Startable, later.Take(MostStartable).Select(l => new StartRowViewModel(this, l.List.Definition, l.Definition.Title, NameIfSeveral(l.List))).ToList(), r => r.Shows);

        var links = IsFocused && Ready.Count + Plain.Count == 0 ? shown.Take(1).SelectMany(o => GoalLinks(o.Definition)) : [];
        Rows.Keep(FocusLinks, LinkChipViewModel.For(links, game?.DisplayName ?? "", this).ToList(), l => l.Shows);

        if (OpenList is { } screen)
        {
            if (Find(screen.File) is { } list) screen.Update(list);
            else OpenList = null;
        }
        foreach (var name in new[] { nameof(HasSeveral), nameof(HasPanel), nameof(Heading), nameof(UsesNeeds), nameof(CanFocus), nameof(NothingOpen), nameof(HasNice), nameof(IsIdle), nameof(OfferedLookup), nameof(CanAddNeed), nameof(HasFocusLinks) }) OnPropertyChanged(name);
    }

    public IReadOnlyList<Goal> GoalsOf(ItemShortfall need) =>
        Playthrough.Goals.Where(goal => need.For.Contains(goal.Definition.Title) && goal.Definition.Needs.Any(n => goal.Definition.GetItemKey(n) == need.Item)).ToList();

    private const int MostStartable = 4;

    // ---- links ----

    /// <summary>The card a goal is connected to, if it's there.</summary>
    public ReferenceItem? CardOf(GoalDefinition entry) => nowPlaying.FindCardOf(entry);
    public ReferenceItem? CardWith(string? id) => nowPlaying.FindCardWith(id);

    /// <summary>A goal's card page, then its own links, then where its name leads.</summary>
    public IReadOnlyList<ListLink> GoalLinks(GoalDefinition entry)
    {
        var card = CardPage(entry);
        return Look.Choose(entry.LookupName, card is null ? OwnLinks(entry) : [card, .. OwnLinks(entry)], []);
    }

    /// <summary>The page a goal's card is.</summary>
    public ListLink? CardPage(GoalDefinition entry) => CardOf(entry) is WebPageCard page ? new ListLink(page.Name, page.Url) : null;

    /// <summary>A goal's links, less the one its card is already.</summary>
    public IReadOnlyList<ListLink> OwnLinks(GoalDefinition entry) => CardOf(entry) is WebPageCard page ? entry.Links.Where(l => l.Url != page.Url).ToList() : entry.Links;

    public IReadOnlyList<ListLink> LinksOf(ItemKey need, IReadOnlyList<ListLink> own)
    {
        if (need.IsPart)
        {
            var goal = Playthrough.Goals.FirstOrDefault(g => string.Equals(g.List.Definition.File, need.List, StringComparison.OrdinalIgnoreCase) && Names.Same(g.Definition.Title, need.Goal!));
            return Look.Choose(goal?.Definition.LookupName ?? need.Goal!, own, []);
        }
        return Look.Choose(need.Name, own, Playthrough.Goals.SelectMany(g => g.Definition.Needs).Where(n => !n.GoalSpecific && Names.Same(n.Name, need.Name)).SelectMany(n => n.Links));
    }

    // ---- the sites names are looked up at ----

    private SitesViewModel? sitesScreen;
    public SitesViewModel Sites => sitesScreen ??= new SitesViewModel(() => sites, SetSites, () => SampleName(ListDefinitions), () => OfferedLookup, () => Questions, () => settingsDialogs);

    private bool SetSites(IReadOnlyList<LookupConfig> now, IReadOnlyList<LookupConfig> wanted, IReadOnlyList<int?> was) =>
        Change(() => LookupSites.Change(new GameEditor(ConfigFolderOf(RequireGame()), recycleBin), RequireGame(), now, wanted, was)) is not { } failed || Told(failed);

    /// <summary>A name in the lists that shows best how a site writes names.</summary>
    public static string SampleName(IEnumerable<GoalListDefinition> lists) =>
        lists.SelectMany(l => l.Goals).SelectMany(e => e.Needs.Select(n => n.Name).Prepend(e.LookupName)).FirstOrDefault(n => n.Contains(' ')) ?? "Some Name";

    /// <summary>Looks names up with a search box that was picked on a page, next to the sites that are there.</summary>
    /// <param name="answered">What <see cref="SearchBox.Script"/> answered.</param>
    public async Task UseSearch(string? answered)
    {
        if (game is not { } of) return;
        if (await FormFrom(SearchBox.ReadAnswer(answered)) is not { } url || game?.FolderPath != of.FolderPath) return;
        var made = new LookupConfig { Url = url };
        // With several at one host it can't be told which this would replace, so it's added.
        var here = sites.Select((l, i) => (l.Url, At: i)).Where(l => LookupConfig.IsUsable(l.Url) && made.IsAt(LookupConfig.Sample(l.Url))).ToList();
        var there = here.FindIndex(l => l.Url == url) is >= 0 and var same ? here[same].At : here.Count == 1 ? here[0].At : -1;
        var first = lookups.Count == 0;
        var wanted = sites.Select((l, i) => (Site: i == there ? new LookupConfig { Name = l.Name, Url = url } : l, Was: (int?)i)).ToList();
        if (there < 0) wanted.Add((made, null));
        if (SetSites(sites, wanted.Select(w => w.Site).ToList(), wanted.Select(w => w.Was).ToList()))
            status.Message = $"Goals and needs {(first ? "now have a link" : there < 0 ? "now also have a link" : "now have their link")} to {LookupSites.HostOf(url)}, found by name. Its name and address are under \"Look-up sites\" in the game's settings.";
    }

    /// <summary>The address to look names up at, as a page shows it. Asks what the page is about when its address doesn't show that by itself.</summary>
    private async Task<string?> FormFrom(SearchBoxAnswer? page)
    {
        if (page?.Form is { } form && LookupConfig.IsUsable(form)) return form;
        if (page?.At is not { } address || !Uri.TryCreate(address, UriKind.Absolute, out var at) || at.PathAndQuery == "/" && at.Fragment.Length < 2)
        {
            status.Message = "Sidecar can't tell from this page how the site is searched. Open the site's page for something with a name of two words or more, or its search results for it. Then right-click the search box there.";
            return null;
        }
        var found = new[] { page.Text, page.Heading }.Select(t => LookUps.FormOf(address, t ?? "")).ToList();
        if (found[0].Url is { } searched && (!LookUps.HasNumber(searched) || await IsRight(searched))) return searched;
        // A heading can say something else than the page's subject, and the address can have a number that goes with it.
        if (found[0].Url is null && found[1].Url is { } told && await IsRight(told)) return told;
        if (!found.Any(f => f.IsUnclear))
        {
            if (await Questions.AskText("What is this page about?", $"Type the name the way the game writes it. Sidecar looks for it in this page's address, to learn how the site writes names:\n{address}", string.IsNullOrWhiteSpace(page.Text) ? page.Heading ?? "" : page.Text) is not { } name) return null;
            found = [LookUps.FormOf(address, name)];
            if (found[0].Url is { } typed) return await IsRight(typed) ? typed : null;
        }
        status.Message = found.Any(f => f.IsUnclear) ? "This page's name is one word, which doesn't show how the site writes longer names. Do the same on the page of something with a name of two words or more."
            : "That name isn't in this page's address, so Sidecar can't tell how the site writes names. Try it on a page about one thing, with that thing's name in the address.";
        return null;
    }

    /// <summary>Shows where the address leads for something in the lists, since only the player can tell whether the site works that way.</summary>
    private async Task<bool> IsRight(string form)
    {
        var name = SampleName(ListDefinitions);
        return await Questions.Confirm("Is this how the site's addresses look?",
            $"For \"{name}\", Sidecar would open:\n{LookupConfig.For(form, name)}"
            + (LookUps.HasNumber(form) ? "\n\nThe number in it may belong only to the page you're on. If so, this doesn't work for this site." : ""), "Use it");
    }

    private static string ConfigFolderOf(GameEntry game) => Path.GetDirectoryName(Path.GetDirectoryName(game.FolderPath)!)!;

    [RelayCommand] private void UseLookup() { if (OfferedLookup is { } url && SetSites(sites, [.. sites, new LookupConfig { Url = url }], [.. sites.Select((_, i) => (int?)i), null])) Say("Goals and needs have a link there now, found by name", null); }

    [RelayCommand]
    private void DeclineLookup()
    {
        if (game is not null) NoLookup.Add(game.FolderName);
        ShowAll();
        messenger.Send(new ListsChanged());
    }

    /// <summary>Keeps a page as the one for a name, instead of what a site finds for it.</summary>
    public bool KeepPage(string name, string? site, string url) =>
        // A page can stay open while its site is renamed or removed.
        site is not null && lookups.Count > 0 && !lookups.Any(l => Names.Same(l.Name, site)) ? Told($"{site} isn't one of the look-up sites anymore. Open the link again and use the page from there.")
        : Change(() => new TermFile(RequireGame().FolderPath).Keep(Look.TermFor(name, site, url), Look.Kept(name, site))) is not { } failed || Told(failed);

    private void SyncGoals(ObservableCollection<OpenGoalViewModel> rows, List<Goal> goals) =>
        Rows.Sync(rows, goals, (r, goal) => r.Goal.Id == goal.Id, goal => new OpenGoalViewModel(this, goal), (r, goal) => r.Update(goal));

    private GoalList? Find(string file) => Playthrough.Lists.FirstOrDefault(l => string.Equals(l.Definition.File, file, StringComparison.OrdinalIgnoreCase));

    /// <summary>The chosen playthrough's lists as their files have them.</summary>
    private IEnumerable<GoalListDefinition> ListDefinitions => Playthrough.Lists.Select(list => list.Definition);

    private string? FocusKey => OpenNow?.FolderPath;

    partial void OnFocusChanged(FocusChoice? value)
    {
        if (loading || value is null || FocusKey is not { } key) return;
        if (value.Id is { } id) focusOf[key] = id; else focusOf.Remove(key);
        ShowAll();
    }

    partial void OnChosenFolderChanged(PlaythroughFolder? value)
    {
        if (loading || value is null || game is null) return;
        chosen[game.FolderName] = value.Folder;
        Reload();
    }

    partial void OnOpenListChanged(ListScreenViewModel? value) => MarkOpen();

    private void MarkOpen()
    {
        foreach (var item in Lists) item.IsOpen = OpenList is { } open && string.Equals(item.List.Definition.File, open.File, StringComparison.OrdinalIgnoreCase);
    }

    private void ClearRows()
    {
        Ready.Clear();
        Needs.Clear();
        Plain.Clear();
        Nice.Clear();
    }

    // ---- notes that link to goals and cards ----

    private readonly NoteReader noteReader = new();

    /// <summary>How the game's notes are linked.</summary>
    public NoteMap Map => nowPlaying.Map;

    private NoteMap MapOf(GameEntry of, IReadOnlyList<ReferenceItem> cards, Playthrough playthrough)
    {
        var paths = NoteFiles.List(of.NotesPath);
        return new NoteMap(NoteTargets.Of(paths, cards, playthrough.Lists.Select(list => list.Definition)), noteReader.Read(paths));
    }

    /// <summary>The notes that link to a goal or to its card, which are one thing to the player.</summary>
    public IReadOnlyList<MentionViewModel> MentionsOf(Goal goal) =>
        Show(Map.Mentions([NoteTargets.Of(goal.List.Definition, goal.Definition), .. CardOf(goal.Definition) is { } card ? new[] { NoteTargets.Of(card) } : []]));

    public IReadOnlyList<MentionViewModel> MentionsOf(ReferenceItem card) =>
        Show(Map.Mentions([NoteTargets.Of(card), .. Playthrough.FindCard(card.Id)?.Goal is { } goal ? new[] { NoteTargets.Of(goal.List.Definition, goal.Definition) } : []]));

    private IReadOnlyList<MentionViewModel> Show(IReadOnlyList<NoteMention> mentions) => MentionViewModel.For(mentions, m => messenger.Send(new NoteWanted(m.Path, m.Line)));

    public NoteLinkEditor? NoteLinks => nowPlaying.Open?.CreateNoteLinkEditor(recycleBin);

    /// <summary>Renames a goal, also in the notes that link to it.</summary>
    public bool RenameGoal(GoalListDefinition list, string title, string newTitle, string? lookup = null)
    {
        if (NoteLinks is not { } links || list.Goals.FirstOrDefault(e => Names.Same(e.Title, title)) is not { } goal) return false;
        LinkedRename? done = null;
        messenger.Send(new GameFilesChanging());
        var worked = Do(() => done = links.Rename(NoteTargets.Of(list, goal), () =>
        {
            var editor = ListEditor;
            editor.RenameGoal(list, title, newTitle);
            if (lookup is not null) editor.SetLookup(list, newTitle.Trim(), lookup);
            return newTitle.Trim();
        }));
        if (worked && done is { } renamed)
        {
            Say($"{title} is called {newTitle.Trim()} now", () => links.Undo(renamed));
            undoing = renamed.Done;
        }
        messenger.Send(new GameFilesChanged());
        return worked;
    }

    // ---- changing ----

    /// <summary>Makes a change and reads everything again. Returns what went wrong, or null. An earlier Undo is over.</summary>
    public string? Attempt(Action change) => Change(change);

    /// <summary>Changes the open game's lists. Only for use inside a change, where a game is open.</summary>
    public ListEditor ListEditor => RequireOpen().CreateListEditor(recycleBin, Today);

    /// <summary>Changes the chosen playthrough's progress. Only for use inside a change, where a game is open.</summary>
    public ProgressEditor ProgressEditor => RequireOpen().CreateProgressEditor(Today);

    private DateOnly Today => DateOnly.FromDateTime(clock());

    private string? Change(Action change)
    {
        if (OpenNow is null) return "No game is open.";
        string? failed = null;
        try { change(); }
        catch (GameChangedException) { failed = "That changed outside Sidecar, so nothing was done. It's been read again; try again."; }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException or ArgumentException or YamlPatchException or OperationCanceledException) { failed = e.Message; }
        if (failed is not null) ClearRows();   // a tick that didn't take has to come off again, so draw the rows afresh
        else ClearNotice();   // its Undo was for the state before this change
        Reload();
        if (failed is null) messenger.Send(new ListsChanged());
        return failed;
    }

    public bool Do(Action change)
    {
        return Attempt(change) is not { } failed || Told(failed);
    }

    /// <summary>Several edits that stand or fall together.</summary>
    public bool DoWhole(Action change) => Do(() => GameFiles.Change(RequireGame().FolderPath, change));

    private bool Told(string failed)
    {
        status.Message = failed;
        return false;
    }

    /// <summary>The same for a change that can reach cards too. It says what was done, with a way back.</summary>
    public bool DoWithCards(Func<CardEditor, IReadOnlyList<FileChange>> change, Func<string>? said = null)
    {
        IReadOnlyList<FileChange> done = [];
        if (Change(() => done = change(RequireOpen().CreateCardEditor(recycleBin, Today))) is { } failed) return Told(failed);
        TellSettings(done);   // first, since reading everything again clears the notice
        if (said is not null) SayWithUndo(said(), done);
        return true;
    }

    private void SayWithUndo(string text, IReadOnlyList<FileChange> done)
    {
        var folder = RequireGame().FolderPath;
        Say(text, () => GameFiles.Undo(folder, done));
        undoing = done;
    }

    private void TellSettings(IReadOnlyList<FileChange> done)
    {
        if (done.Any(c => Path.GetFileName(c.Path).Equals("game.yaml", StringComparison.OrdinalIgnoreCase))) messenger.Send(new GameSettingsChanged());
    }

    // ---- working on, later ----

    public void Start(GoalListDefinition list, string title)
    {
        Started? started = null;
        DoWithCards(c => (started = c.Start(list.File, title)).Changes, () => WorkingOn(title));
    }

    public static string WorkingOn(string title) => $"Working on {title}";

    public void PutInLater(GoalListDefinition list, string title)
    {
        IReadOnlyList<FileChange> done = [];
        if (Do(() => done = GameFiles.Change(RequireGame().FolderPath, () => ProgressEditor.PutInLater(list, title)))) SayWithUndo($"{title} is for later now", done);
    }

    // ---- one including another ----

    public bool HasCards => Cards.Count > 0;

    /// <summary>Connects a goal to a card that's there, as starting from the card does.</summary>
    public async Task Connect(Goal goal)
    {
        var entry = goal.Definition;
        var free = Cards.Where(c => c.Id is null || Playthrough.FindCard(c.Id)?.Goal is null).ToList();
        if (free.Count == 0) { await Questions.Inform("Connect to a card", "Every card in Reference has a goal already."); return; }
        var choices = free.Select(c => (Text: free.Count(o => Names.Same(o.Name, c.Name)) > 1 ? $"{c.Name} ({c.Location})" : c.Name, Card: c)).ToList();
        // What looks like the same thing comes first.
        bool Alike(ReferenceItem card) => Names.Same(card.Name, entry.Title) || card is WebPageCard page && entry.Links.Any(l => l.Url == page.Url);
        choices = Names.InOrder(choices, c => c.Text).OrderByDescending(c => Alike(c.Card)).ToList();
        if (await Questions.Pick("Connect to a card", $"Which card in Reference is \"{entry.Title}\" for?", choices.Select(c => c.Text).ToList()) is not { } at) return;
        DoWithCards(c => c.Connect(choices[at].Card, goal.List.Definition, entry.Title), () => $"{entry.Title} is connected to its card now");
    }

    /// <summary>A goal as one side of including: with its card, when it has one.</summary>
    public static GoalOrCard AsChoice(Goal goal) => new GoalSide(goal.List.Definition, goal.Definition.Title, goal.Card?.Item);

    /// <summary>A card as one side of including: as its goal, when it has one.</summary>
    public static GoalOrCard AsChoice(ReferenceCard card) => card.Goal is { } goal ? AsChoice(goal) : new CardSide(card.Item);

    /// <summary>Asks what else belongs to a goal, and makes it part of it.</summary>
    public Task Include(Goal goal) => Include(AsChoice(goal), goal.List,
        card => goal.CanInclude(card) && (card.Goal is { } connected ? goal.Includes.All(g => g.Id != connected.Id) : goal.Card?.Includes.Contains(card) != true),
        other => goal.CanInclude(other) && goal.Includes.All(g => g.Id != other.Id));

    /// <summary>Asks what else belongs to a card, and makes it part of it.</summary>
    public Task Include(ReferenceCard card) => card.Goal is { } goal ? Include(goal)
        : Include(new CardSide(card.Item), null, other => card.CanInclude(other) && !card.Includes.Contains(other), _ => true);

    /// <summary>The same for a card that nothing refers to yet, which the playthrough doesn't know.</summary>
    public Task Include(ReferenceItem card) => Include(new CardSide(card), null, _ => true, _ => true);

    /// <param name="list">The bigger goal's list, whose other goals it can include.</param>
    /// <param name="fitsCard">Whether a card can go in: nothing it includes is the bigger one, and it isn't in already.</param>
    /// <param name="fitsGoal">The same for a goal in the list.</param>
    private async Task Include(GoalOrCard bigger, GoalList? list, Func<ReferenceCard, bool> fitsCard, Func<Goal, bool> fitsGoal)
    {
        var choices = new List<(string Text, GoalOrCard Choice)>();
        if (bigger.Card is not null)
            foreach (var other in Cards.Where(c => c != bigger.Card))
            {
                var card = Playthrough.FindCard(other.Id);
                if (card is not null && !fitsCard(card)) continue;
                GoalOrCard choice = card?.Goal is { } connected ? new GoalSide(connected.List.Definition, connected.Definition.Title, other) : new CardSide(other);
                choices.Add((other.Name, choice));
            }
        if (list is not null)
            foreach (var other in list.Goals.Where(g => !Names.Same(g.Definition.Title, bigger.Name)))
                if ((bigger.Card is null || other.Card is null) && fitsGoal(other)) choices.Add((other.Definition.Title, new GoalSide(list.Definition, other.Definition.Title)));
        if (choices.Count == 0)
        {
            await Questions.Inform("Include another", bigger.Card is null ? "A goal can include others in the same list, and there are none left. With a card in Reference each, they can be in different lists." : "There's nothing else in Reference to include.");
            return;
        }
        // Two of one name say what else they are.
        static string Telling(GoalOrCard c) => c switch
        {
            { Card: { } of } => of.Location,
            GoalSide goal => goal.List.Name,
            _ => "",
        };
        choices = choices.Select(c => choices.Count(o => Names.Same(o.Text, c.Text)) > 1 ? (Text: $"{c.Text} ({Telling(c.Choice)})", c.Choice) : c).ToList();
        choices = Names.InOrder(choices, c => c.Text);
        if (await Questions.Pick("Include another", $"What's part of \"{bigger.Name}\"? It keeps its own links, needs and tick.", choices.Select(c => c.Text).ToList()) is not { } at) return;
        DoWithCards(c => c.Include(bigger, choices[at].Choice), () => $"{bigger.Name} includes {choices[at].Choice.Name} now");
    }

    public void Exclude(GoalOrCard bigger, GoalOrCard smaller) =>
        DoWithCards(c => c.Exclude(bigger, smaller), () => $"{smaller.Name} isn't part of {bigger.Name} anymore");

    /// <summary>Goes to a goal: its card's page, or its place in its list.</summary>
    public void OpenGoal(Goal goal)
    {
        var place = new ListWanted(goal.List.Definition.File, goal.Definition.Title);
        if (goal.Definition.Card is { } card) messenger.Send(new CardWanted(card, OrElse: place));
        else Receive(place);
    }

    /// <summary>Ticking means having enough, and using it on the finished goals that take it. Unticking means having none.</summary>
    public void Tick(ItemShortfall need) => SetHave(need, need.Met ? 0 : Math.Max(need.Have, need.Total));

    public void SetHave(ItemShortfall need, int amount)
    {
        if (need.TakenByFinished && amount >= need.Total)
        {
            // It's used up on goals that are finished already, so it would leave the panel without a trace.
            IReadOnlyList<FileChange> done = [];
            if (Do(() => done = GameFiles.Change(RequireGame().FolderPath, () => ProgressEditor.Spend(need, amount))))
                SayWithUndo($"{need.Name}: used on {string.Join(", ", need.ForFinished.Select(f => f.Title))}", done);
            return;
        }
        SetHave(need.Item, amount);
    }

    public void SetHave(ItemKey need, int amount)
    {
        var (got, had) = (Playthrough.Progress.DateOf(need), Playthrough.GetAmountHeld(need));
        if (!Do(() => ProgressEditor.SetHave(need, amount))) return;
        // One stray click shouldn't cost a count.
        if (amount == 0 && had > 1) Say($"{need.Label}: {had} down to none", () => ProgressEditor.SetHave(need, had, got));
    }

    public void Finish(GoalListDefinition list, string title)
    {
        Finished? finished = null;
        if (!Do(() => finished = ProgressEditor.Finish(list, title)) || finished is null) return;
        var used = finished.Spent.Count == 0 ? "" : $". Used {string.Join(", ", finished.Spent.Select(s => $"{s.Amount} {s.Need.Label}"))}";
        Say($"{finished.Title}: Done{used}", () => ProgressEditor.Undo(finished));
    }

    public bool Group(GoalListDefinition list, IReadOnlyList<string> titles, string goal)
    {
        Grouped? grouped = null;
        if (!Do(() => grouped = ListEditor.Group(list, titles, goal)) || grouped is null) return false;
        Say($"{grouped.Goal} now needs {(titles.Count == 1 ? titles[0] : $"{titles.Count} more things")}", () => ListEditor.Undo(grouped));
        return true;
    }

    public IReadOnlyList<string> NeedNames() => NamesIn(Everywhere);
    public static IReadOnlyList<string> NamesIn(Playthrough playthrough) => playthrough.Goals.SelectMany(goal => goal.Definition.Needs)
        .Select(n => n.Name).DistinctBy(Names.Key).Order(StringComparer.CurrentCultureIgnoreCase).ToList();

    public string? AddNeed(GoalChoice entry, string name, int? amount, bool usedUp, bool part = false, bool nice = false) =>
        Attempt(() => ListEditor.AddNeed(Find(entry.ListFile)?.Definition ?? throw new GameChangedException(), entry.Title, name, amount, usedUp, part, nice));

    private List<GoalChoice> OpenChoices() => Names.InOrder(Playthrough.ActiveGoals, u => u.Definition.Title).Select(u => new GoalChoice(u.List.Definition.File, u.Definition.Title, NameIfSeveral(u.List))).ToList();

    private string? NameIfSeveral(GoalList list) => Playthrough.Lists.Count > 1 ? list.Definition.Name : null;

    [RelayCommand]
    private void StartNeed()
    {
        var entries = OpenChoices();
        // The one that's shown, else the first in the order of the lists, which is the player's own.
        var first = Focus?.Id ?? Playthrough.ActiveGoals.Select(u => (GoalId?)u.Id).FirstOrDefault();
        Form = new NeedFormViewModel(this, entries, entries.FirstOrDefault(e => e.Id == first), () => Form = null);
    }

    // ---- saying what just happened ----

    public event Action<string, bool>? Said;

    private void Say(string text, Action? undoWith)
    {
        (Notice, undo, CanUndo, undoing) = (text, undoWith, undoWith is not null, []);
        Said?.Invoke(text, CanUndo);
    }

    /// <summary>What the Undo on offer puts back.</summary>
    private IReadOnlyList<FileChange> undoing = [];

    /// <summary>Copying changes nothing, so a way back that's on offer stays.</summary>
    private void SayCopied(string text) { if (CanUndo) Said?.Invoke(text, false); else Say(text, null); }

    [RelayCommand]
    private void Undo()
    {
        if (undo is not { } back) return;
        var done = undoing;
        if (done.Count > 0) messenger.Send(new GameFilesChanging());
        if (Do(back)) TellSettings(done);
        if (done.Count > 0) messenger.Send(new GameFilesChanged());
    }

    private void ClearNotice() => (undo, CanUndo, Notice) = (null, false, null);

    // ---- lists and pages ----

    public void Receive(ListWanted message) => ShowList(message.File, message.Title);

    public void Receive(GoalStartWanted message) => Start(message.List, message.Title);

    /// <summary>A card that's in this playthrough is taken with its goal.</summary>
    public void Receive(IncludeWanted message) =>
        message.Done = Playthrough.FindCard(message.Card.Id) is { } card ? Include(card) : Include(message.Card);

    /// <summary>The reference material reads again with everything else.</summary>
    public void Receive(CardsChanged message) => Reload();

    /// <summary>The window is told when a list comes into the center or leaves it, before the views are, as it always was.</summary>
    protected override void OnPropertyChanged(System.ComponentModel.PropertyChangedEventArgs e)
    {
        if (e.PropertyName == nameof(IsListOpen) && IsListOpen) messenger.Send(new ListOpened());
        else if (e.PropertyName == nameof(IsListOpen)) messenger.Send(new ListClosed());
        base.OnPropertyChanged(e);
    }

    /// <summary>Opens a list, with one of its entries opened up if given.</summary>
    public void ShowList(string file, string? title = null)
    {
        if (Find(file) is not { } list) return;
        var screen = new ListScreenViewModel(this, list);
        screen.Update(list);
        if (title is not null && screen.Goals.FirstOrDefault(e => Names.Same(e.Title, title)) is { } entry) entry.IsOpen = true;
        OpenList = screen;
    }

    public void Open(ListLink link) => messenger.Send(new LinkWanted(Look.Open(link)));

    /// <summary>Opens a page that was found by name, to go to the right one from there.</summary>
    public void Fix(ListLink link) => messenger.Send(new LinkWanted(Look.Open(link) with { IsWrong = true }));

    public void CopyAddress(ListLink link) => CopyAddress(Look.Open(link).Link.Url);

    public void CopyAddress(string url)
    {
        desktop.CopyText(url);
        SayCopied("Copied the link");
    }

    public void CopyName(string name)
    {
        desktop.CopyText(name);
        SayCopied($"Copied \"{name}\"");
    }

    public void OpenInBrowser(ListLink link) => OpenInBrowser(Look.Open(link).Link.Url);
    public void OpenInBrowser(string url) { if (GameLibrary.IsWebUrl(url)) desktop.Open(new Uri(url)); }

    /// <summary>The card a link stands for, when it's the page of one.</summary>
    public ReferenceItem? CardAt(ListLink link) => link.Found is null ? Cards.OfType<WebPageCard>().Where(c => c.Url == link.Url && c.Name == link.Title).OrderByDescending(c => c.Id is not null).FirstOrDefault() : null;

    /// <summary>Changes where a card's page is, or where a name leads at a site.</summary>
    /// <param name="its">The card, when it's known; another could have the same name and address.</param>
    public async Task EditAddress(ListLink link, ReferenceItem? its = null)
    {
        if (game is not { } of) return;
        if ((its ?? CardAt(link)) is WebPageCard card)
        {
            if (await Questions.AskText("Change the address", $"The web page of \"{card.Name}\" in Reference:", card.Url) is not { } to || to == card.Url || game?.FolderPath != of.FolderPath) return;
            DoWithCards(c => c.Update(card, card.Title, card.Groups.Count == 1 ? card.Groups[0] : null, null, to), () => $"{card.Name} has another address now");
        }
        else if (Look.Open(link) is { For: { } name } opened)
        {
            if (await Questions.EditText("Change the address", $"The page for \"{name}\"{(opened.Site is null ? "" : $" at {opened.Site}")}. Leave it empty to go back to what's found by name.", opened.Link.Url, lines: 1) is not { } typed || game?.FolderPath != of.FolderPath) return;
            if (typed.Trim() == opened.Link.Url) return;
            if (typed.Trim().Length > 0) KeepPage(name, opened.Site, typed.Trim());
            else if (Look.Kept(name, opened.Site) is { } kept && Change(() => new TermFile(of.FolderPath).Forget(kept)) is { } failed) Told(failed);
        }
    }

    /// <summary>Puts a goal in another list, with where it stands.</summary>
    public async Task MoveToList(GoalListDefinition list, string title)
    {
        if (game is not { } of) return;
        var others = Names.InOrder(ListDefinitions.Where(l => l.Readable && l.Path != list.Path), l => l.Name);
        if (others.Count == 0) { await Questions.Inform("Move to another list", "There is no other list yet."); return; }
        if (await Questions.Pick("Move to another list", $"Which list gets \"{title}\"?", others.Select(l => l.Name).ToList()) is not { } at || game?.FolderPath != of.FolderPath) return;
        IReadOnlyList<FileChange> done = [];
        if (Do(() => done = GameFiles.Change(of.FolderPath, () => ListEditor.MoveGoalTo(list, title, others[at])))) SayWithUndo($"{title} is in {others[at].Name} now", done);
    }

    /// <summary>Puts a link in another goal, and with <paramref name="moves"/> takes it from where it is.</summary>
    public async Task SendLink(GoalListDefinition list, string title, string? need, ListLink link, bool moves)
    {
        if (game is null) return;
        var goals = ListDefinitions.Where(l => l.Readable).SelectMany(l => l.Goals.Select(e => (List: l, e.Title))).Where(g => need is not null || g.List.Path != list.Path || !Names.Same(g.Title, title)).ToList();
        var several = goals.Select(g => g.List.Path).Distinct().Count() > 1;
        var choices = Names.InOrder(goals.Select(g => (Text: several ? $"{g.Title} ({g.List.Name})" : g.Title, Goal: g)), c => c.Text);
        var what = moves ? "Move to another goal" : "Copy to another goal";
        if (choices.Count == 0) await Questions.Inform(what, "There is no other goal yet.");
        else if (await Questions.Pick(what, $"Which goal gets the link \"{link.Label}\"?", choices.Select(c => c.Text).ToList()) is { } at)
        {
            var to = choices[at].Goal;
            IReadOnlyList<FileChange> done = [];
            if (Do(() => done = GameFiles.Change(game.FolderPath, () => { if (moves) ListEditor.MoveLinkTo(list, title, need, link, to.List, to.Title); else ListEditor.AddLink(to.List, to.Title, null, link); })))
                SayWithUndo(done.Count == 0 ? $"{to.Title} has that link already" : $"{(moves ? "Moved" : "Copied")} the link to {to.Title}", done);
        }
    }

    /// <summary>Lets the sites names are looked up at be changed.</summary>
    [RelayCommand]
    private async Task EditLookup()
    {
        if (game is null) return;
        Sites.Refresh();
        await settingsDialogs.ShowSites(Sites);
    }

    [RelayCommand] private Task NewList() => NewListWith(null);

    /// <summary>Creates a list and opens it, or puts a page in it as its first entry and leaves the page in view.</summary>
    public async Task NewListWith(ListLink? link)
    {
        if (game is null || await Questions.AskText("New list", "What is it a list of?") is not { } name) return;
        var shared = true;
        if (HasSeveral)
        {
            var choice = await Questions.Choose("New list", $"Which playthroughs use \"{name}\"?", "All of them", $"Only {ChosenFolder?.Name}");
            if (choice < 0) return;
            shared = choice == 0;
        }
        string? file = null;
        if (!Do(() => file = ListEditor.CreateList(name, shared)) || file is null) return;
        if (link is null) ShowList(file);
        else if (Find(file) is { } list) AddGoal(list.Definition, link);
    }

    /// <summary>Adds the page as a new entry.</summary>
    public void AddGoal(GoalListDefinition list, ListLink link)
    {
        string? title = null;
        if (Do(() => title = ListEditor.AddGoal(list, link.Label, link)) && title is not null) Say($"Added \"{title}\" to {list.Name}", () => ListEditor.RemoveGoal(list, title));
    }

    /// <summary>Attaches the page to an entry, or to one of its needs.</summary>
    public void Attach(GoalListDefinition list, string title, string? need, ListLink link)
    {
        if (list.Goals.FirstOrDefault(e => Names.Same(e.Title, title)) is { } entry
            && (need is null ? entry.Links : entry.Needs.FirstOrDefault(n => Names.Same(n.Name, need))?.Links)?.Any(l => l.Url == link.Url) == true)
            Say($"{need ?? title} already has this page", null);
        else if (Do(() => ListEditor.AddLink(list, title, need, link)))
            Say($"Attached the page to {need ?? title}", () => ListEditor.RemoveLink(list, title, need, link));
    }

    public void Dispose() => Detach();
}
