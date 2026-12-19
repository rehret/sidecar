using System.Collections.ObjectModel;
using System.Text.RegularExpressions;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using Sidecar.App.Services;
using Sidecar.Core.Config;
using Sidecar.Core.IO;
using Sidecar.Core.Lists;
using Sidecar.Core.Notes;
using Sidecar.Core.Reference;
using Sidecar.Core.Yaml;

namespace Sidecar.App.ViewModels;

/// <summary>
/// The game's lists: the sidebar section, the panel with what's still needed, and the list that's open.
/// Every change is written right away, then everything is read again and the rows are updated in place.
/// </summary>
public sealed partial class ListsViewModel(Action<string> report, Action<OpenedLink> openLink, IRecycleBin recycleBin, Func<DateTime> clock) : ObservableObject, ITellsWhatHappened, IDisposable
{
    private readonly Dictionary<string, EntryId> focusOf = new(StringComparer.OrdinalIgnoreCase);
    private Dictionary<string, string> chosen = new(StringComparer.OrdinalIgnoreCase);
    private FolderWatcher? watcher;
    private GameEntry? game;
    private bool loading;
    private Action<ListEditor>? undo;
    private string? shownFor;   // the playthrough the rows, the strip and the form belong to

    public IDialogs? Dialogs { get; set; }

    /// <summary>Everything was read again.</summary>
    public event Action? Reloaded;

    /// <summary>Something was changed here.</summary>
    public event Action? Changed;

    public string? PlaythroughFolder => Playthrough?.Folder;

    /// <summary>The playthrough in use, for the record of when it was played.</summary>
    public string? Key => game is null || Playthrough is null ? null : PlaySessions.Key(game.FolderName, Playthrough.Folder);

    /// <summary>What was read last.</summary>
    public Tracker Track { get; private set; } = Empty;

    /// <summary>Every list in the game, for what holds in all playthroughs: which needs there are, and their kind.</summary>
    public Tracker Everywhere { get; private set; } = Empty;

    /// <summary>The game's reference material, which goals can be connected to.</summary>
    public IReadOnlyList<ReferenceItem> Cards { get; private set; } = [];
    private static Tracker Empty => new([], new Progress("", new Dictionary<string, int>(), [], []));

    public ObservableCollection<PlaythroughInfo> Playthroughs { get; } = [];
    public ObservableCollection<ListItemViewModel> Lists { get; } = [];
    public ObservableCollection<OpenEntryViewModel> Ready { get; } = [];
    public ObservableCollection<NeedRowViewModel> Needs { get; } = [];
    public ObservableCollection<OpenEntryViewModel> Plain { get; } = [];
    public ObservableCollection<NeedRowViewModel> Nice { get; } = [];
    public bool HasNice => Nice.Count > 0;

    /// <summary>Goals for later, offered when nothing is being worked on.</summary>
    public ObservableCollection<StartRowViewModel> Startable { get; } = [];
    public bool IsIdle => Startable.Count > 0;
    public ObservableCollection<FocusChoice> FocusChoices { get; } = [];
    /// <summary>The links of the entry the panel is narrowed to. Not once it's ready or without needs: then its title is there to click.</summary>
    public ObservableCollection<LinkChipViewModel> FocusLinks { get; } = [];
    public bool HasFocusLinks => FocusLinks.Count > 0;

    [ObservableProperty] private PlaythroughInfo? playthrough;
    [ObservableProperty, NotifyPropertyChangedFor(nameof(IsFocused))] private FocusChoice? focus;
    [ObservableProperty, NotifyPropertyChangedFor(nameof(IsListOpen))] private ListScreenViewModel? openList;
    [ObservableProperty, NotifyPropertyChangedFor(nameof(CanAddNeed))] private NeedFormViewModel? form;
    [ObservableProperty] private string? notice;
    [ObservableProperty] private bool canUndo;
    [ObservableProperty] private string? problem;

    /// <summary>What's known about finding pages by name.</summary>
    public LookUps Look { get; private set; } = new([], []);
    private IReadOnlyList<LookupConfig> lookups = [];

    /// <summary>Games, by folder, whose offer to look names up was turned down.</summary>
    public HashSet<string> NoLookup { get; set; } = new(StringComparer.OrdinalIgnoreCase);

    /// <summary>An address to look names up by, going by the links that are there.</summary>
    public string? OfferedLookup => game is null || lookups.Count > 0 || NoLookup.Contains(game.FolderName) ? null : LookUps.Detect(Everywhere.Lists);

    /// <summary>Opens a card's own page. False when there's no such card.</summary>
    public Func<string, bool>? OpenCard { get; set; }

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
    public bool HasPanel => Track.Lists.Any(l => l.Entries.Count > 0) || Problem is not null;
    public string Heading => UsesNeeds ? "Still needed" : "Still open";
    public bool UsesNeeds => Track.Lists.Any(l => l.Entries.Any(e => e.Needs.Count > 0));
    public bool CanFocus => FocusChoices.Count > 2;
    public bool NothingOpen => Ready.Count + Needs.Count + Plain.Count + Nice.Count == 0 && !IsIdle && Problem is null;
    public bool CanAddNeed => Form is null && UsesNeeds && Track.Active().Any() && Track.State.Readable;

    // ---- reading ----

    public void Show(GameEntry? entry)
    {
        entry = entry?.Config is null ? null : entry;
        var same = entry is not null && string.Equals(entry.FolderPath, game?.FolderPath, StringComparison.OrdinalIgnoreCase);
        game = entry;
        if (!same)
            OpenList = null;
        if (!same || watcher is null)
        {
            watcher?.Dispose();
            watcher = entry is null ? null : FolderWatcher.Start(entry.FolderPath, Reload, e => report($"Won't notice lists changed outside Sidecar: {e}"));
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
        loading = true;
        try
        {
            var found = game is null ? [] : ListFiles.Playthroughs(game.FolderPath);
            if (!found.SequenceEqual(Playthroughs))
            {
                Playthrough = null;
                Playthroughs.Clear();
                foreach (var p in found) Playthroughs.Add(p);
            }
            Playthrough = game is null ? null : InUse(game, Playthroughs);
            Cards = game is null ? [] : new ReferenceFiles(game.FolderPath, recycleBin).Load().Items;
            lookups = game is null ? [] : Named(GameLibrary.LoadGame(game.FolderPath).Config?.Lookup ?? []);
            Look = new LookUps(lookups, game is null ? [] : new TermFile(game.FolderPath).Load().Terms);
            Everywhere = game is null ? Empty : new Tracker(ListFiles.AllLists(game.FolderPath), Empty.State);
            Track = game is null || Playthrough is null ? Empty
                : new Tracker(ListFiles.Lists(game.FolderPath, Playthrough.Folder), ListFiles.LoadProgress(game.FolderPath, Playthrough.Folder), CardEditor.Includes(Cards));
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException)
        {
            report($"Couldn't read this game's lists: {e.Message}");   // keep showing what was read before
        }
        finally { loading = false; }
        ShowAll();
        Reloaded?.Invoke();
    }

    private PlaythroughInfo? InUse(GameEntry of, IReadOnlyCollection<PlaythroughInfo> among)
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
        Problem = string.Join("\n", Track.State.Problems.Concat(Track.Lists.Where(l => !l.Readable).SelectMany(l => l.Problems))) is { Length: > 0 } text ? text : null;
        var open = Track.Active().ToList();   // in the order of their lists
        Rows.Sync(Lists, Track.Lists, (r, l) => r.List.Path == l.Path, l => new ListItemViewModel(this, l), (r, l) => r.Update(l, open.Count(o => ReferenceEquals(o.List, l))));
        MarkOpen();
        Form?.Offer(OpenChoices());

        var choices = Names.InOrder(open, o => o.Entry.Title).Select(o => new FocusChoice(new EntryId(o.List.File, o.Entry.Title), "Only: " + o.Entry.Title, NameIfSeveral(o.List))).Prepend(new FocusChoice(null, "Everything")).ToList();
        loading = true;
        try
        {
            if (!choices.SequenceEqual(FocusChoices))
            {
                Focus = null;
                FocusChoices.Clear();
                foreach (var c in choices) FocusChoices.Add(c);
            }
            var wanted = FocusKey is { } key && focusOf.TryGetValue(key, out var id) ? id : (EntryId?)null;
            Focus = choices.FirstOrDefault(c => c.Id == wanted) ?? choices[0];
        }
        finally { loading = false; }

        var focused = open.Where(o => new EntryId(o.List.File, o.Entry.Title) == Focus!.Id).Select(o => Track.NodeOf(o.List, o.Entry)).SelectMany(n => Track.AllSmaller(n).Prepend(n)).ToHashSet();
        var shown = open.Where(o => !IsFocused || focused.Contains(Track.NodeOf(o.List, o.Entry))).ToList();
        SyncEntries(Ready, shown.Where(o => Track.IsReady(o.Entry)).ToList());
        SyncEntries(Plain, shown.Where(o => Track.Required(o.Entry).Count == 0 && Track.CanFinish(o.Entry) && !Track.IsReady(o.Entry)).ToList());
        Rows.Sync(Needs, Track.Needs(Focus?.Id).OrderBy(n => n.Met).ToList(), (r, n) => r.Need == n.Need, n => new NeedRowViewModel(this, n), (r, n) => r.Update(n));
        Rows.Sync(Nice, Track.NiceToHave(Focus?.Id).OrderBy(n => n.Met).ToList(), (r, n) => r.Need == n.Need, n => new NeedRowViewModel(this, n), (r, n) => r.Update(n));
        var later = open.Count > 0 ? [] : Track.Unfinished().ToList();
        Rows.Keep(Startable, later.Take(MostStartable).Select(l => new StartRowViewModel(this, l.List, l.Entry.Title, NameIfSeveral(l.List))).ToList(), r => r.Shows);

        var links = IsFocused && Ready.Count + Plain.Count == 0 ? shown.Take(1).SelectMany(o => GoalLinks(o.Entry)) : [];
        Rows.Keep(FocusLinks, LinkChipViewModel.For(links, game?.DisplayName ?? "", this).ToList(), l => l.Shows);

        if (OpenList is { } screen)
        {
            if (Find(screen.File) is { } list) screen.Update(list);
            else OpenList = null;
        }
        foreach (var name in new[] { nameof(HasSeveral), nameof(HasPanel), nameof(Heading), nameof(UsesNeeds), nameof(CanFocus), nameof(NothingOpen), nameof(HasNice), nameof(IsIdle), nameof(OfferedLookup), nameof(CanAddNeed), nameof(HasFocusLinks) }) OnPropertyChanged(name);
    }

    public IReadOnlyList<(GameList List, ListEntry Entry)> GoalsOf(OpenNeed need) =>
        Track.Lists.SelectMany(l => l.Entries.Select(e => (List: l, Entry: e))).Where(u => need.For.Contains(u.Entry.Title) && u.Entry.Needs.Any(n => Track.RefOf(u.Entry, n) == need.Need)).Select(u => (u.List, u.Entry)).ToList();

    private const int MostStartable = 4;

    // ---- links ----

    /// <summary>The card a goal is connected to, if it's there.</summary>
    public ReferenceItem? CardOf(ListEntry entry) => CardWith(entry.Card);
    public ReferenceItem? CardWith(string? id) => id is null ? null : Cards.FirstOrDefault(c => string.Equals(c.Id, id, StringComparison.OrdinalIgnoreCase));

    /// <summary>A goal's card page, then its own links, then where its name leads.</summary>
    public IReadOnlyList<ListLink> GoalLinks(ListEntry entry)
    {
        var card = CardPage(entry);
        return Look.Choose(entry.LookupName, card is null ? OwnLinks(entry) : [card, .. OwnLinks(entry)], []);
    }

    /// <summary>The page a goal's card is.</summary>
    public ListLink? CardPage(ListEntry entry) => CardOf(entry) is { File: null } page ? new ListLink(page.Name, page.Url!) : null;

    /// <summary>A goal's links, less the one its card is already.</summary>
    public IReadOnlyList<ListLink> OwnLinks(ListEntry entry) => CardOf(entry) is { File: null } page ? entry.Links.Where(l => l.Url != page.Url).ToList() : entry.Links;

    public IReadOnlyList<ListLink> LinksOf(NeedRef need, IReadOnlyList<ListLink> own)
    {
        if (need.IsPart)
        {
            var goal = Track.Lists.Where(l => string.Equals(l.File, need.List, StringComparison.OrdinalIgnoreCase)).SelectMany(l => l.Entries).FirstOrDefault(e => Names.Same(e.Title, need.Goal!));
            return Look.Choose(goal?.LookupName ?? need.Goal!, own, []);
        }
        return Look.Choose(need.Name, own, Track.Lists.SelectMany(l => l.Entries).SelectMany(e => e.Needs).Where(n => !n.Part && Names.Same(n.Name, need.Name)).SelectMany(n => n.Links));
    }

    /// <summary>Sets the addresses that names are looked up at, the main one first.</summary>
    public bool SetLookups(IEnumerable<string> lines) => Change(() => SetLookups(new GameEditor(ConfigFolderOf(game!), recycleBin), game!, lookups, lines)) is not { } failed || Told(failed);

    /// <summary>The same from anywhere.</summary>
    /// <param name="lines">An address each, with "Name: " before it or not. Without one, a site that's there keeps its name.</param>
    public static void SetLookups(GameEditor editor, GameEntry game, IReadOnlyList<LookupConfig> now, IEnumerable<string> lines)
    {
        var typed = lines.Select(LookupLine).Where(l => l.Url.Length > 0).DistinctBy(l => l.Url).Select(l => new LookupConfig { Name = l.Name ?? "", Url = l.Url }).ToList();
        // The names links have now, which kept pages go by. One that can't be used has no links.
        var names = new Queue<string>(Named(now).Select(n => n.Name));
        var known = now.Select(n => new LookupConfig { Url = n.Url, Name = LookupConfig.IsUsable(n.Url) ? names.Dequeue() : n.Name }).ToList();
        var was = LookupMatch.Of(typed, known);
        var sites = typed.Select((t, i) => new LookupConfig { Url = t.Url, Name = t.Name.Length > 0 ? t.Name : was[i] is { } at ? known[at].Name : "" }).ToList();
        if (sites.Where(l => l.Name.Length > 0).GroupBy(l => Names.Key(l.Name)).FirstOrDefault(g => g.Count() > 1) is { } twice)
            throw new ArgumentException($"Two sites are called \"{twice.First().Name}\". Give each a name of its own.");
        sites = Named(sites, keepAll: true);

        var renamed = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        for (var i = 0; i < sites.Count; i++)
            if (was[i] is { } at && LookupConfig.IsUsable(known[at].Url) && known[at].Name != sites[i].Name) renamed.TryAdd(known[at].Name, sites[i].Name);
        // A site that's gone leaves its pages behind. They mustn't count for one that has its name now.
        foreach (var gone in known.Where((k, at) => !was.Contains(at) && sites.Any(s => Names.Same(s.Name, k.Name)) && !renamed.ContainsKey(k.Name)))
            renamed[gone.Name] = Free(HostOf(gone.Url), name => sites.Concat(known).Any(s => Names.Same(s.Name, name)));
        // Both files change or neither does.
        GameFiles.Change(game.FolderPath, () =>
        {
            editor.SetLookups(game.FolderName, sites, now, was);
            new TermFile(game.FolderPath).RenameSites(renamed);
        });
    }

    private static string Free(string name, Func<string, bool> isTaken)
    {
        var free = name;
        for (var i = 2; isTaken(free); i++) free = $"{name} {i}";
        return free;
    }

    /// <summary>"Wiki: https://..." or only the address.</summary>
    private static (string? Name, string Url) LookupLine(string line) =>
        LookupName().Match(line.Trim()) is { Success: true } m ? (m.Groups[1].Value, m.Groups[2].Value) : (null, line.Trim());

    [GeneratedRegex(@"^(.*\S)\s*:\s+(\S+)$")]
    private static partial Regex LookupName();

    /// <summary>The sites the way they're typed, with the names their links have.</summary>
    public static string LookupLines(IEnumerable<LookupConfig> sites) => string.Join("\n", Named(sites, keepAll: true).Select(s => s.Name.Length > 0 ? $"{s.Name}: {s.Url}" : s.Url));

    /// <summary>The sites that can be used, each with a name that no other has: kept pages go by it.</summary>
    private static List<LookupConfig> Named(IEnumerable<LookupConfig> sites, bool keepAll = false)
    {
        var all = sites.Where(s => keepAll || LookupConfig.IsUsable(s.Url)).ToList();
        var named = new List<LookupConfig>();
        foreach (var site in all)
        {
            // A name that was given goes before one that's made up here.
            var isGiven = !string.IsNullOrWhiteSpace(site.Name);
            bool IsTaken(string name) => named.Any(n => Names.Same(n.Name, name)) || !isGiven && all.Any(s => Names.Same(s.Name, name));
            var name = isGiven ? site.Name : SiteName(site.Url);
            named.Add(new LookupConfig { Name = IsTaken(name) ? Free(HostOf(site.Url), IsTaken) : name, Url = site.Url });
        }
        return named;
    }

    private static string HostOf(string url) => Uri.TryCreate(LookupConfig.Sample(url), UriKind.Absolute, out var site) ? LinkLabel.Short(site.GetLeftPart(UriPartial.Authority), "") : "";

    /// <summary>Looks names up with a search box that was picked on a page, next to the sites that are there.</summary>
    /// <param name="answered">What <see cref="SearchBox.Script"/> answered.</param>
    public async Task UseSearch(string? answered)
    {
        if (game is not { } of) return;
        if (await FormFrom(SearchBox.Read(answered)) is not { } url || game?.FolderPath != of.FolderPath) return;
        var made = new LookupConfig { Url = url };
        // With several at one host it can't be told which this would replace, so it's added.
        var here = lookups.Select((l, i) => (l.Url, At: i)).Where(l => made.IsAt(LookupConfig.Sample(l.Url))).ToList();
        var there = here.FindIndex(l => l.Url == url) is >= 0 and var same ? here[same].At : here.Count == 1 ? here[0].At : -1;
        var first = lookups.Count == 0;
        if (SetLookups(there < 0 ? lookups.Select(l => l.Url).Append(url) : lookups.Select((l, i) => i == there ? url : l.Url)))
            report($"Goals and needs {(first ? "now have a link" : there < 0 ? "now also have a link" : "now have their link")} to {HostOf(url)}, found by name. The game's settings have its name and address.");
    }

    /// <summary>The address to look names up at, as a page shows it. Asks what the page is about when its address doesn't show that by itself.</summary>
    private async Task<string?> FormFrom(SearchBoxAnswer? page)
    {
        if (page?.Form is { } form && LookupConfig.IsUsable(form)) return form;
        if (page?.At is not { } address || !Uri.TryCreate(address, UriKind.Absolute, out var at) || at.PathAndQuery == "/" && at.Fragment.Length < 2)
        {
            report("Sidecar can't tell from this page how the site is searched. Open the site's page for something with a name of two words or more, or its search results for it. Then right-click the search box there.");
            return null;
        }
        var found = new[] { page.Text, page.Heading }.Select(t => LookUps.FormOf(address, t ?? "")).ToList();
        if (found[0].Url is { } searched && (!LookUps.HasNumber(searched) || await IsRight(searched))) return searched;
        // A heading can say something else than the page's subject, and the address can have a number that goes with it.
        if (found[0].Url is null && found[1].Url is { } told && await IsRight(told)) return told;
        if (!found.Any(f => f.IsUnclear))
        {
            if (Dialogs is null || await Dialogs.AskText("What is this page about?", $"Type the name the way the game writes it. Sidecar looks for it in this page's address, to learn how the site writes names:\n{address}", string.IsNullOrWhiteSpace(page.Text) ? page.Heading ?? "" : page.Text) is not { } name) return null;
            found = [LookUps.FormOf(address, name)];
            if (found[0].Url is { } typed) return await IsRight(typed) ? typed : null;
        }
        report(found.Any(f => f.IsUnclear) ? "This page's name is one word, which doesn't show how the site writes longer names. Do the same on the page of something with a name of two words or more."
            : "That name isn't in this page's address, so Sidecar can't tell how the site writes names. Try it on a page about one thing, with that thing's name in the address.");
        return null;
    }

    /// <summary>Shows where the address leads for something in the lists, since only the player can tell whether the site works that way.</summary>
    private async Task<bool> IsRight(string form)
    {
        var name = Track.Lists.SelectMany(l => l.Entries).SelectMany(e => e.Needs.Select(n => n.Name).Prepend(e.LookupName)).FirstOrDefault(n => n.Contains(' ')) ?? "Some Name";
        return Dialogs is not null && await Dialogs.Confirm("Is this how the site's addresses look?",
            $"For \"{name}\", Sidecar would open:\n{LookupConfig.For(form, name)}"
            + (LookUps.HasNumber(form) ? "\n\nThe number in it may belong only to the page you're on. If so, this doesn't work for this site." : ""), "Use it");
    }

    private static string ConfigFolderOf(GameEntry game) => Path.GetDirectoryName(Path.GetDirectoryName(game.FolderPath)!)!;

    /// <summary>What to call links to the site.</summary>
    private static string SiteName(string url) => !Uri.TryCreate(LookupConfig.Sample(url), UriKind.Absolute, out var site) ? "" : site.Host.Contains("wiki", StringComparison.OrdinalIgnoreCase) ? "Wiki" : LinkLabel.Short(site.GetLeftPart(UriPartial.Authority), "");

    [RelayCommand] private void UseLookup() { if (OfferedLookup is { } url && SetLookups([url])) Say("Goals and needs have a link there now, found by name", null); }

    [RelayCommand]
    private void DeclineLookup()
    {
        if (game is not null) NoLookup.Add(game.FolderName);
        ShowAll();
        Changed?.Invoke();
    }

    /// <summary>Keeps a page as the one for a name, instead of what a site finds for it.</summary>
    public bool KeepPage(string name, string? site, string url) =>
        // A page can stay open while its site is renamed or removed.
        site is not null && lookups.Count > 0 && !lookups.Any(l => Names.Same(l.Name, site)) ? Told($"{site} isn't one of the look-up sites anymore. Open the link again and use the page from there.")
        : Change(() => new TermFile(game!.FolderPath).Keep(Look.TermFor(name, site, url), Look.Kept(name, site))) is not { } failed || Told(failed);

    private void SyncEntries(ObservableCollection<OpenEntryViewModel> rows, List<(GameList List, ListEntry Entry)> items) =>
        Rows.Sync(rows, items, (r, i) => r.IsFor(i.List, i.Entry), i => new OpenEntryViewModel(this, i.List, i.Entry), (r, i) => r.Update(i.List, i.Entry));

    private GameList? Find(string file) => Track.Lists.FirstOrDefault(l => string.Equals(l.File, file, StringComparison.OrdinalIgnoreCase));

    private string? FocusKey => game is null || Playthrough is null ? null : ListFiles.PlaythroughPath(game.FolderPath, Playthrough.Folder);

    partial void OnFocusChanged(FocusChoice? value)
    {
        if (loading || value is null || FocusKey is not { } key) return;
        if (value.Id is { } id) focusOf[key] = id; else focusOf.Remove(key);
        ShowAll();
    }

    partial void OnPlaythroughChanged(PlaythroughInfo? value)
    {
        if (loading || value is null || game is null) return;
        chosen[game.FolderName] = value.Folder;
        Reload();
    }

    partial void OnOpenListChanged(ListScreenViewModel? value) => MarkOpen();

    private void MarkOpen()
    {
        foreach (var item in Lists) item.IsOpen = OpenList is { } open && string.Equals(item.List.File, open.File, StringComparison.OrdinalIgnoreCase);
    }

    private void ClearRows()
    {
        Ready.Clear();
        Needs.Clear();
        Plain.Clear();
        Nice.Clear();
    }

    // ---- changing ----

    /// <summary>Makes a change and reads everything again. Returns what went wrong, or null. An earlier Undo is over.</summary>
    public string? Attempt(Action<ListEditor> change) => Change(() => change(new ListEditor(game!.FolderPath, Playthrough!.Folder, recycleBin, Today)));

    private DateOnly Today => DateOnly.FromDateTime(clock());

    private string? Change(Action change)
    {
        if (game is null || Playthrough is null) return "No game is open.";
        string? failed = null;
        try { change(); }
        catch (GameChangedException) { failed = "That changed outside Sidecar, so nothing was done. It's been read again; try again."; }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException or ArgumentException or YamlPatchException or OperationCanceledException) { failed = e.Message; }
        if (failed is not null) ClearRows();   // a tick that didn't take has to come off again, so draw the rows afresh
        else ClearNotice();   // its Undo was for the state before this change
        Reload();
        if (failed is null) Changed?.Invoke();
        return failed;
    }

    public bool Do(Action<ListEditor> change)
    {
        return Attempt(change) is not { } failed || Told(failed);
    }

    private bool Told(string failed)
    {
        report(failed);
        return false;
    }

    /// <summary>The same for a change that can reach cards too. It says what was done, with a way back.</summary>
    public bool DoWithCards(Func<CardEditor, IReadOnlyList<FileChange>> change, Func<string>? said = null)
    {
        IReadOnlyList<FileChange> done = [];
        if (Change(() => done = change(new CardEditor(game!.FolderPath, Playthrough!.Folder, recycleBin, Today))) is { } failed) return Told(failed);
        TellSettings(done);   // first, since reading everything again clears the notice
        if (said is not null) SayWithUndo(said(), done);
        return true;
    }

    private void SayWithUndo(string text, IReadOnlyList<FileChange> done)
    {
        var folder = game!.FolderPath;
        Say(text, _ => GameFiles.Undo(folder, done));
        undoing = done;
    }

    /// <summary>The game's own file changed, so its pages have to be read again too.</summary>
    public event Action? SettingsChanged;

    private void TellSettings(IReadOnlyList<FileChange> done)
    {
        if (done.Any(c => Path.GetFileName(c.Path).Equals("game.yaml", StringComparison.OrdinalIgnoreCase))) SettingsChanged?.Invoke();
    }

    // ---- working on, later ----

    public void Start(GameList list, string title)
    {
        Started? started = null;
        DoWithCards(c => (started = c.Start(list.File, title)).Changes, () => Told(title, started!));
    }

    /// <summary>What starting a goal did. The first time in a list, that's more than it seems.</summary>
    public static string Told(string title, Started started) => $"Working on {title}" + (started.Along > 0 ? $", and on {started.Along} more you'd begun" : "")
        + (started.Later == 0 ? "" : started.Later == 1 ? ". The other one is in Later" : $". The other {started.Later} are in Later");

    public void PutInLater(GameList list, string title)
    {
        IReadOnlyList<FileChange> done = [];
        if (Do(e => done = GameFiles.Change(game!.FolderPath, () => e.PutInLater(list, title)))) SayWithUndo($"{title} is for later now", done);
    }

    public void ShowEverything(GameList list)
    {
        IReadOnlyList<FileChange> done = [];
        if (Do(e => done = GameFiles.Change(game!.FolderPath, () => e.ShowEverything(list)))) SayWithUndo($"Everything in {list.Name} is open again", done);
    }

    // ---- one including another ----

    private GoalOrCard AsChoice(GoalNode node) => new(CardWith(node.Card), node.List, node.Entry?.Title);

    /// <summary>Asks what else belongs to a goal or card, and makes it part of it.</summary>
    /// <param name="card">For a card that nothing refers to yet, which the tracker doesn't know.</param>
    public async Task Include(GoalNode? node, ReferenceItem? card = null)
    {
        if (Dialogs is null) return;
        var bigger = node is null ? new GoalOrCard(card) : AsChoice(node);
        var inside = node is null ? [] : Track.Smaller(node);
        bool Fits(GoalNode other) => node is null || Track.CanInclude(node, other) && !inside.Contains(other);
        var choices = new List<(string Text, GoalOrCard Choice)>();
        if (bigger.Card is not null)
            foreach (var other in Cards.Where(c => c != bigger.Card))
            {
                var goal = Track.GoalOf(other.Id);
                if (other.Id is null || Fits(Track.NodeOfCard(other.Id))) choices.Add((other.Name, new GoalOrCard(other, goal?.List, goal?.Entry.Title)));
            }
        if (bigger.List is { } list)
            foreach (var entry in list.Entries.Where(e => !Names.Same(e.Title, bigger.Title!)))
                if (Track.NodeOf(list, entry) is var other && (bigger.Card is null || other.Card is null) && Fits(other)) choices.Add((entry.Title, new GoalOrCard(null, list, entry.Title)));
        if (choices.Count == 0)
        {
            await Dialogs.Inform("Include another", bigger.Card is null ? "A goal can include others in the same list, and there are none left. With a card in Reference each, they can be in different lists." : "There's nothing else in Reference to include.");
            return;
        }
        // Two of one name say what else they are.
        static string Telling(GoalOrCard c) => c.Card is { } of ? of.File ?? of.Url ?? "" : c.List!.Name;
        choices = choices.Select(c => choices.Count(o => Names.Same(o.Text, c.Text)) > 1 ? (Text: $"{c.Text} ({Telling(c.Choice)})", c.Choice) : c).ToList();
        choices = Names.InOrder(choices, c => c.Text);
        if (await Dialogs.Pick("Include another", $"What's part of \"{bigger.Name}\"? It keeps its own links, needs and tick.", choices.Select(c => c.Text).ToList()) is not { } at) return;
        DoWithCards(c => c.Include(bigger, choices[at].Choice), () => $"{bigger.Name} includes {choices[at].Choice.Name} now");
    }

    public void Exclude(GoalNode bigger, GoalNode smaller) =>
        DoWithCards(c => c.Exclude(bigger, smaller), () => $"{NameOf(smaller)} isn't part of {NameOf(bigger)} anymore");

    public string NameOf(GoalNode node) => node.Entry?.Title ?? CardWith(node.Card)?.Name ?? node.Card ?? "";

    /// <summary>Goes to a goal: its card's page, or its place in its list.</summary>
    public void OpenGoal(GameList list, ListEntry entry)
    {
        if (entry.Card is null || OpenCard?.Invoke(entry.Card) != true) ShowList(list.File, entry.Title);
    }

    /// <summary>Ticking means having enough, and using it on the finished goals that take it. Unticking means having none.</summary>
    public void Tick(OpenNeed need) => SetHave(need, need.Met ? 0 : Math.Max(need.Have, need.Total));

    public void SetHave(OpenNeed need, int amount)
    {
        if (need.TakenByFinished && amount >= need.Total)
        {
            // It's used up on goals that are finished already, so it would leave the panel without a trace.
            IReadOnlyList<FileChange> done = [];
            if (Do(e => done = GameFiles.Change(game!.FolderPath, () => e.Spend(need, amount))))
                SayWithUndo($"{need.Name}: used on {string.Join(", ", need.ForFinished.Select(f => f.Title))}", done);
            return;
        }
        SetHave(need.Need, amount);
    }

    public void SetHave(NeedRef need, int amount)
    {
        var (got, had) = (Track.State.DateOf(need), Track.Have(need));
        if (!Do(e => e.SetHave(need, amount))) return;
        // One stray click shouldn't cost a count.
        if (amount == 0 && had > 1) Say($"{need.Label}: {had} down to none", e => e.SetHave(need, had, got));
    }

    public void Finish(GameList list, string title)
    {
        Finished? finished = null;
        if (!Do(e => finished = e.Finish(list, title)) || finished is null) return;
        var used = finished.Spent.Count == 0 ? "" : $". Used {string.Join(", ", finished.Spent.Select(s => $"{s.Amount} {s.Need.Label}"))}";
        Say($"{finished.Title}: {finished.List.Stages.LastOrDefault() ?? "Done"}{used}", e => e.Undo(finished));
    }

    public bool Group(GameList list, IReadOnlyList<string> titles, string goal)
    {
        Grouped? grouped = null;
        if (!Do(e => grouped = e.Group(list, titles, goal)) || grouped is null) return false;
        Say($"{grouped.Goal} now needs {(titles.Count == 1 ? titles[0] : $"{titles.Count} more things")}", e => e.Undo(grouped));
        return true;
    }

    public void SetStage(GameList list, string title, string stage)
    {
        if (list.Stages.Count > 0 && Names.Same(stage, list.Stages[^1])) Finish(list, title);
        else Do(e => e.SetState(list, title, stage, false));
    }

    /// <summary>The stage worth showing: none while it's still the first, and one the list no longer has by its own name.</summary>
    public string? StageLabel(GameList list, ListEntry entry)
    {
        if (list.Stages.Count == 0) return null;
        var at = Track.StageOf(list, entry);
        return at == 0 ? null : at > 0 ? list.Stages[at] : $"{Track.ProgressOf(list, entry)?.Stage} (not a stage anymore)";
    }

    public IReadOnlyList<string> NeedNames() => NamesIn(Everywhere);
    public static IReadOnlyList<string> NamesIn(Tracker track) => track.Lists.SelectMany(l => l.Entries).SelectMany(e => e.Needs)
        .Select(n => n.Name).DistinctBy(Names.Key).Order(StringComparer.CurrentCultureIgnoreCase).ToList();

    public string? AddNeed(EntryChoice entry, string name, int? amount, bool usedUp, bool part = false, bool nice = false) =>
        Attempt(e => e.AddNeed(Find(entry.ListFile) ?? throw new GameChangedException(), entry.Title, name, amount, usedUp, part, nice));

    private List<EntryChoice> OpenChoices() => Names.InOrder(Track.Active(), u => u.Entry.Title).Select(u => new EntryChoice(u.List.File, u.Entry.Title, NameIfSeveral(u.List))).ToList();

    private string? NameIfSeveral(GameList list) => Track.Lists.Count > 1 ? list.Name : null;

    [RelayCommand]
    private void StartNeed()
    {
        var entries = OpenChoices();
        // The one that's shown, else the first in the order of the lists, which is the player's own.
        var first = Focus?.Id ?? Track.Active().Select(u => (EntryId?)new EntryId(u.List.File, u.Entry.Title)).FirstOrDefault();
        Form = new NeedFormViewModel(this, entries, entries.FirstOrDefault(e => e.Id == first), () => Form = null);
    }

    // ---- saying what just happened ----

    public event Action<string, bool>? Said;

    private void Say(string text, Action<ListEditor>? undoWith)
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
        if (Do(back)) TellSettings(done);
    }

    private void ClearNotice() => (undo, CanUndo, Notice) = (null, false, null);

    // ---- lists and pages ----

    /// <summary>Opens a list, with one of its entries opened up if given.</summary>
    public void ShowList(string file, string? title = null)
    {
        if (Find(file) is not { } list) return;
        var screen = new ListScreenViewModel(this, list);
        screen.Update(list);
        if (title is not null && screen.Entries.FirstOrDefault(e => Names.Same(e.Title, title)) is { } entry) entry.IsOpen = true;
        OpenList = screen;
    }

    public void Open(ListLink link) => openLink(Look.Open(link));

    /// <summary>Opens a page that was found by name, to go to the right one from there.</summary>
    public void Fix(ListLink link) => openLink(Look.Open(link) with { IsWrong = true });

    /// <summary>Puts text on the clipboard.</summary>
    public Action<string>? CopyText { get; set; }

    public void CopyAddress(ListLink link) => CopyAddress(Look.Open(link).Link.Url);

    public void CopyAddress(string url)
    {
        CopyText?.Invoke(url);
        SayCopied("Copied the link");
    }

    public void CopyName(string name)
    {
        CopyText?.Invoke(name);
        SayCopied($"Copied \"{name}\"");
    }

    /// <summary>Opens a web address, or a file, in the program that Windows has for it.</summary>
    public Action<Uri>? OpenOutside { get; set; }

    public void OpenInBrowser(ListLink link) => OpenInBrowser(Look.Open(link).Link.Url);
    public void OpenInBrowser(string url) { if (GameLibrary.IsWebUrl(url)) OpenOutside?.Invoke(new Uri(url)); }

    /// <summary>The card a link stands for, when it's the page of one.</summary>
    public ReferenceItem? CardAt(ListLink link) => link.Found is null ? Cards.Where(c => c.File is null && c.Url == link.Url && c.Name == link.Title).OrderByDescending(c => c.Id is not null).FirstOrDefault() : null;

    /// <summary>Changes where a card's page is, or where a name leads at a site.</summary>
    /// <param name="its">The card, when it's known; another could have the same name and address.</param>
    public async Task EditAddress(ListLink link, ReferenceItem? its = null)
    {
        if (Dialogs is null || game is not { } of) return;
        if ((its ?? CardAt(link)) is { } card)
        {
            if (await Dialogs.AskText("Change the address", $"The web page of \"{card.Name}\" in Reference:", card.Url!) is not { } to || to == card.Url || game?.FolderPath != of.FolderPath) return;
            DoWithCards(c => c.Update(card, card.Title, card.Groups.Count == 1 ? card.Groups[0] : null, card.Source, to), () => $"{card.Name} has another address now");
        }
        else if (Look.Open(link) is { For: { } name } opened)
        {
            if (await Dialogs.EditText("Change the address", $"The page for \"{name}\"{(opened.Site is null ? "" : $" at {opened.Site}")}. Leave it empty to go back to what's found by name.", opened.Link.Url, lines: 1) is not { } typed || game?.FolderPath != of.FolderPath) return;
            if (typed.Trim() == opened.Link.Url) return;
            if (typed.Trim().Length > 0) KeepPage(name, opened.Site, typed.Trim());
            else if (Look.Kept(name, opened.Site) is { } kept && Change(() => new TermFile(of.FolderPath).Forget(kept)) is { } failed) Told(failed);
        }
    }

    /// <summary>Puts a goal in another list, with where it stands.</summary>
    public async Task MoveToList(GameList list, string title)
    {
        if (Dialogs is null || game is not { } of) return;
        var others = Names.InOrder(Track.Lists.Where(l => l.Readable && l.Path != list.Path), l => l.Name);
        if (others.Count == 0) { await Dialogs.Inform("Move to another list", "There is no other list yet."); return; }
        if (await Dialogs.Pick("Move to another list", $"Which list gets \"{title}\"?", others.Select(l => l.Name).ToList()) is not { } at || game?.FolderPath != of.FolderPath) return;
        IReadOnlyList<FileChange> done = [];
        if (Do(e => done = GameFiles.Change(of.FolderPath, () => e.MoveEntryTo(list, title, others[at])))) SayWithUndo($"{title} is in {others[at].Name} now", done);
    }

    /// <summary>Puts a link in another goal, and with <paramref name="moves"/> takes it from where it is.</summary>
    public async Task SendLink(GameList list, string title, string? need, ListLink link, bool moves)
    {
        if (Dialogs is null || game is null) return;
        var goals = Track.Lists.Where(l => l.Readable).SelectMany(l => l.Entries.Select(e => (List: l, e.Title))).Where(g => need is not null || g.List.Path != list.Path || !Names.Same(g.Title, title)).ToList();
        var several = goals.Select(g => g.List.Path).Distinct().Count() > 1;
        var choices = Names.InOrder(goals.Select(g => (Text: several ? $"{g.Title} ({g.List.Name})" : g.Title, Goal: g)), c => c.Text);
        var what = moves ? "Move to another goal" : "Copy to another goal";
        if (choices.Count == 0) await Dialogs.Inform(what, "There is no other goal yet.");
        else if (await Dialogs.Pick(what, $"Which goal gets the link \"{link.Label}\"?", choices.Select(c => c.Text).ToList()) is { } at)
        {
            var to = choices[at].Goal;
            IReadOnlyList<FileChange> done = [];
            if (Do(e => done = GameFiles.Change(game.FolderPath, () => { if (moves) e.MoveLinkTo(list, title, need, link, to.List, to.Title); else e.AddLink(to.List, to.Title, null, link); })))
                SayWithUndo(done.Count == 0 ? $"{to.Title} has that link already" : $"{(moves ? "Moved" : "Copied")} the link to {to.Title}", done);
        }
    }

    /// <summary>What the dialog for changing the addresses by hand says.</summary>
    public const string LookupHelp = $"Sites that find a page by name, one per line, like \"Wiki: https://wiki.example/{LookupConfig.Place}\". The first part is what its links are called, and {LookupConfig.Place} is where the name goes. For a site that writes names its own way, type one of {LookupConfig.Others} instead. Every goal and need gets a link to each. The easy way to add one is to open the site in Sidecar, right-click its search box and pick \"{SearchBox.MenuText}\".";

    /// <summary>Lets the addresses names are looked up at be changed by hand.</summary>
    [RelayCommand]
    private async Task EditLookup()
    {
        if (Dialogs is not null && await Dialogs.EditText("Links by name", LookupHelp, lookups.Count > 0 ? LookupLines(lookups) : OfferedLookup ?? "", lines: 4) is { } text) SetLookups(text.Split('\n'));
    }

    [RelayCommand] private Task NewList() => NewListWith(null);

    /// <summary>Creates a list and opens it, or puts a page in it as its first entry and leaves the page in view.</summary>
    public async Task NewListWith(ListLink? link)
    {
        if (game is null || Dialogs is null || await Dialogs.AskText("New list", "What is it a list of?") is not { } name) return;
        var shared = true;
        if (HasSeveral)
        {
            var choice = await Dialogs.Choose("New list", $"Which playthroughs use \"{name}\"?", "All of them", $"Only {Playthrough?.Name}");
            if (choice < 0) return;
            shared = choice == 0;
        }
        string? file = null;
        if (!Do(e => file = e.CreateList(name, shared)) || file is null) return;
        if (link is null) ShowList(file);
        else if (Find(file) is { } list) AddEntry(list, link);
    }

    /// <summary>Adds the page as a new entry.</summary>
    public void AddEntry(GameList list, ListLink link)
    {
        string? title = null;
        if (Do(e => title = e.AddEntry(list, link.Label, link)) && title is not null) Say($"Added \"{title}\" to {list.Name}", e => e.RemoveEntry(list, title));
    }

    /// <summary>Attaches the page to an entry, or to one of its needs.</summary>
    public void Attach(GameList list, string title, string? need, ListLink link)
    {
        if (list.Entries.FirstOrDefault(e => Names.Same(e.Title, title)) is { } entry
            && (need is null ? entry.Links : entry.Needs.FirstOrDefault(n => Names.Same(n.Name, need))?.Links)?.Any(l => l.Url == link.Url) == true)
            Say($"{need ?? title} already has this page", null);
        else if (Do(e => e.AddLink(list, title, need, link)))
            Say($"Attached the page to {need ?? title}", e => e.RemoveLink(list, title, need, link));
    }

    public void Dispose() => Detach();
}
