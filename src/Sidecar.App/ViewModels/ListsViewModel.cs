using System.Collections.ObjectModel;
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
public sealed partial class ListsViewModel(Action<string> report, Action<ListLink> openLink, IRecycleBin recycleBin, Func<DateTime> clock) : ObservableObject, IDisposable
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
    public bool NothingOpen => Ready.Count + Needs.Count + Plain.Count == 0 && Problem is null;
    public bool CanAddNeed => Form is null && UsesNeeds && Track.Unfinished().Any() && Track.State.Readable;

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
        var open = Track.Unfinished().ToList();
        Rows.Sync(Lists, Track.Lists, (r, l) => r.List.Path == l.Path, l => new ListItemViewModel(this, l), (r, l) => r.Update(l, open.Count(o => ReferenceEquals(o.List, l))));
        MarkOpen();
        Form?.Offer(OpenChoices());

        var choices = open.Select(o => new FocusChoice(new EntryId(o.List.File, o.Entry.Title), "Only: " + o.Entry.Title, NameIfSeveral(o.List))).Prepend(new FocusChoice(null, "Everything")).ToList();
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

        var shown = open.Where(o => !IsFocused || new EntryId(o.List.File, o.Entry.Title) == Focus!.Id).ToList();
        SyncEntries(Ready, shown.Where(o => Track.IsReady(o.Entry)).ToList());
        SyncEntries(Plain, shown.Where(o => o.Entry.Needs.Count == 0).ToList());
        Rows.Sync(Needs, Track.Needs(Focus?.Id).OrderBy(n => n.Met).ToList(), (r, n) => r.Need == n.Need, n => new NeedRowViewModel(this, n), (r, n) => r.Update(n));

        var links = IsFocused && Ready.Count + Plain.Count == 0 ? shown.SelectMany(o => o.Entry.Links) : [];
        Rows.Keep(FocusLinks, LinkChipViewModel.For(links, game?.DisplayName ?? "", Open).ToList(), l => l.Shows);

        if (OpenList is { } screen)
        {
            if (Find(screen.File) is { } list) screen.Update(list);
            else OpenList = null;
        }
        foreach (var name in new[] { nameof(HasSeveral), nameof(HasPanel), nameof(Heading), nameof(UsesNeeds), nameof(CanFocus), nameof(NothingOpen), nameof(CanAddNeed), nameof(HasFocusLinks) }) OnPropertyChanged(name);
    }

    public IReadOnlyList<(GameList List, ListEntry Entry)> GoalsOf(OpenNeed need) =>
        Track.Lists.SelectMany(l => l.Entries.Select(e => (List: l, Entry: e))).Where(u => need.For.Contains(u.Entry.Title) && u.Entry.Needs.Any(n => Track.RefOf(u.Entry, n) == need.Need)).Select(u => (u.List, u.Entry)).ToList();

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
    }

    // ---- changing ----

    /// <summary>Makes a change and reads everything again. Returns what went wrong, or null. An earlier Undo is over.</summary>
    public string? Attempt(Action<ListEditor> change)
    {
        if (game is null || Playthrough is null) return "No game is open.";
        string? failed = null;
        try { change(new ListEditor(game.FolderPath, Playthrough.Folder, recycleBin, DateOnly.FromDateTime(clock()))); }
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
        if (Attempt(change) is not { } failed) return true;
        report(failed);
        return false;
    }

    public void SetHave(OpenNeed need, int amount)
    {
        if (need.ForFinished.Count > 0 && amount >= need.Total)
        {
            // It's used up on goals that are finished already, so it would leave the panel without a trace.
            IReadOnlyList<FileChange> done = [];
            if (Do(e => done = GameFiles.Change(game!.FolderPath, () => e.Spend(need, amount))))
                Say($"{need.Name}: used on {string.Join(", ", need.ForFinished.Select(f => f.Title))}", _ => GameFiles.Undo(game!.FolderPath, done));
            return;
        }
        var got = Track.State.DateOf(need.Need);
        if (!Do(e => e.SetHave(need.Need, amount))) return;
        // One stray click shouldn't cost a count.
        if (amount == 0 && need.Have > 1) Say($"{need.Name}: {need.Have} down to none", e => e.SetHave(need.Need, need.Have, got));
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

    public string? AddNeed(EntryChoice entry, string name, int? amount, bool usedUp) =>
        Attempt(e => e.AddNeed(Find(entry.ListFile) ?? throw new GameChangedException(), entry.Title, name, amount, usedUp));

    private List<EntryChoice> OpenChoices() => Track.Unfinished().Select(u => new EntryChoice(u.List.File, u.Entry.Title, NameIfSeveral(u.List))).ToList();

    private string? NameIfSeveral(GameList list) => Track.Lists.Count > 1 ? list.Name : null;

    [RelayCommand]
    private void StartNeed()
    {
        var entries = OpenChoices();
        Form = new NeedFormViewModel(this, entries, entries.FirstOrDefault(e => e.Id == Focus?.Id), () => Form = null);
    }

    // ---- the strip that says what just happened ----

    private void Say(string text, Action<ListEditor>? undoWith) => (Notice, undo, CanUndo) = (text, undoWith, undoWith is not null);

    [RelayCommand]
    private void Undo()
    {
        if (undo is { } back) Do(back);
    }

    [RelayCommand]
    private void ClearNotice() => (Notice, undo, CanUndo) = (null, null, false);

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

    public void Open(ListLink link) => openLink(link);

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
