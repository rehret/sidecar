using System.Collections.ObjectModel;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using CommunityToolkit.Mvvm.Messaging;
using Sidecar.App.Services;
using Sidecar.App.Services.Dialogs;
using Sidecar.App.ViewModels.Lists;
using Sidecar.App.ViewModels.Messages;
using Sidecar.App.ViewModels.Notes;
using Sidecar.App.ViewModels.Reference;
using Sidecar.Core.Config;
using Sidecar.Core.Journals;
using Sidecar.Core.Lists.Goals;
using Sidecar.Core.Lists.Tracking;
using Sidecar.Core.Yaml;

namespace Sidecar.App.ViewModels.Home;

/// <summary>
/// Where a game opens: what happened last time, what's next, and the goals closest to done.
/// Everything is worked out again on each refresh; what's being typed stays, and so do rows that still hold.
/// </summary>
public sealed partial class HomeViewModel : ObservableObject, ITellsWhatHappened
{
    private const int FewEntries = 3, MostListed = 3, ManyEntries = 8, MostGoals = 4, MostLately = 6, LongAwayDays = 14;

    /// <summary>Asks for changes to a journal entry. Set by the main view model.</summary>
    public IJournalDialogs? JournalDialogs { get; set; }

    private readonly ListsViewModel lists;
    private readonly NowPlaying nowPlaying;
    private readonly GamePages pages;
    private readonly GameApps apps;
    private readonly StatusLine status;
    private readonly IMessenger messenger;
    private readonly NotesViewModel notes;
    private readonly ReferenceViewModel reference;
    private readonly PlaySessions plays;
    private readonly Func<DateTime> clock;
    private Journal journal = new([], []);
    private PlaySession? last;
    private string? shownFor;   // the playthrough the boxes and the Undo belong to
    private string? person;
    private bool showAll;
    private Action<JournalFile>? undo;

    public bool CanUndo => undo is not null;
    public event Action<string, bool>? Said;

    /// <param name="lists">For the goals: opening, finishing and ticking them, and their links.</param>
    /// <param name="messenger">The window's messages, for opening pages and notes.</param>
    /// <param name="notes">Read for whether there are notes, and the one edited last.</param>
    /// <param name="reference">Read for whether there's reference material.</param>
    public HomeViewModel(ListsViewModel lists, NowPlaying nowPlaying, GamePages pages, GameApps apps, StatusLine status, IMessenger messenger, NotesViewModel notes, ReferenceViewModel reference, PlaySessions plays, Func<DateTime> clock)
    {
        (this.lists, this.nowPlaying, this.pages, this.apps, this.status, this.messenger, this.notes, this.reference, this.plays, this.clock) = (lists, nowPlaying, pages, apps, status, messenger, notes, reference, plays, clock);
        LastBox = new JournalBoxViewModel(box => Save(box, aboutLast: true), KeepDrafts);
        NowBox = new JournalBoxViewModel(box => Save(box, aboutLast: false), KeepDrafts);
    }

    private DateOnly Today => DateOnly.FromDateTime(clock());

    public string Title { get; private set; } = "";
    public string Played { get; private set; } = "";

    /// <summary>The latest entry, when it covers the last session.</summary>
    public JournalRowViewModel? Latest { get; private set; }
    /// <summary>What Sidecar can tell about a session nothing was written about.</summary>
    public string? Recap { get; private set; }
    public bool HasLast => Latest is not null || Recap is not null;
    public string? LastPage { get; private set; }
    public bool ShowsLastBox { get; private set; }
    public string LastBoxHeading { get; private set; } = "";
    public bool ShowsNowBox { get; private set; }
    public JournalBoxViewModel LastBox { get; }
    public JournalBoxViewModel NowBox { get; }

    public ObservableCollection<GoalViewModel> Goals { get; } = [];
    public ObservableCollection<JournalRowViewModel> Earlier { get; } = [];
    public string EarlierHeading { get; private set; } = "";
    public bool HasMoreEarlier { get; private set; }
    public ObservableCollection<PersonViewModel> People { get; } = [];
    public ObservableCollection<JournalRowViewModel> PersonLines { get; } = [];
    public ObservableCollection<LatelyRow> Lately { get; } = [];
    public string? Problems { get; private set; }
    public bool HasGoals => Goals.Count > 0;
    public bool HasEarlier => Earlier.Count > 0;
    public bool HasPeople => People.Count > 0;
    public bool HasLately => Lately.Count > 0;

    /// <summary>The goal closest to done, opened up. The others are in Goals.</summary>
    public TopGoalViewModel? Top { get; private set; }
    public string NoGoalsHeading { get; private set; } = "";
    public string NoGoalsText { get; private set; } = "";

    /// <summary>The game's picture, a file that may have changed since.</summary>
    public string? Picture { get; private set; }
    /// <summary>What each part of Sidecar is for, while fewer than three of lists, pages, Reference and notes are in use.</summary>
    public bool ShowsParts { get; private set; }
    public bool NoLists { get; private set; }
    public bool NoPages { get; private set; }
    public bool NoReference { get; private set; }
    public bool NoNotes { get; private set; }
    public bool NoApps { get; private set; }
    public bool NoLookups { get; private set; }
    /// <summary>The card on what Sidecar can do has the first list's button, so the card with no goals leaves it out.</summary>
    public bool PartsStartList => ShowsParts && NoLists;
    /// <summary>Little to show yet, so the picture gets more room.</summary>
    public bool IsSparse => !HasLast && !HasEarlier && !HasLately && !HasGoals;

    [ObservableProperty] private string? notice;

    // ---- showing ----

    /// <summary>Coming to home, rather than staying on it: the closest goal is worked out again.</summary>
    public void Arrive()
    {
        Top = null;
        Refresh();
    }

    public void Refresh()
    {
        if (nowPlaying.Key is not { } key || nowPlaying.Folder?.Folder is not { } playthrough || nowPlaying.Game is not { } game) return;
        var record = plays.FindRecord(key);
        if (shownFor != key)
        {
            shownFor = key;
            (person, showAll, Top) = (null, false, null);
            ClearNotice();
            LastBox.Load(record.LastDraft);
            NowBox.Load(record.NowDraft);
        }
        journal = new JournalFile(game.FolderPath, playthrough).Load();
        var now = record.Now(clock());
        last = record.Last(clock()) ?? Guess(now?.Day ?? Today);
        var latest = journal.Entries.FirstOrDefault();
        // Written in that session, or since: on a later day, or in the one going on.
        var covered = last is null || journal.Entries.Any(e => e.Date > last.Day || e.Date == last.Day && last.Written || e.Date == now?.Day && now!.Written);
        if (LastBox.Draft is null && NowBox.Draft is { } left && left.Day < (now?.Day ?? Today))
        {
            // Typed when stopping but never saved: by now it's about an earlier session.
            LastBox.Load(left);
            NowBox.Load(null);
            KeepDrafts();
        }

        Title = game.DisplayName;
        Played = string.Join(" · ", new[] { (last ?? now) is { } played ? $"Last played {When.Ago(played.Day, Today)}" : null, nowPlaying.HasSeveral ? nowPlaying.Folder?.Name : null }.Where(s => s is not null));
        var row = covered && latest is not null ? Row(latest) : null;
        if (row is null || Latest?.Shows.Equals(row.Shows) != true) Latest = row;
        Recap = covered || !journal.Readable ? null : Told(last!);
        // What's typed is never hidden, also when its session has been covered or isn't the last one anymore.
        ShowsLastBox = journal.Readable && !covered || LastBox.Draft is not null;
        ShowsNowBox = journal.Readable && (covered || now is not null) || NowBox.Draft is not null;
        LastBoxHeading = LastBox.Draft?.Day is { } about && about != last?.Day ? $"Not saved yet, about {When.Day(about, Today)}" : "Anything to add about last time?";

        ShowGoals(game.DisplayName);
        ShowOpenButton(now);
        Picture = GamePicture.Find(game.FolderPath);
        var away = last is not null && Today.DayNumber - last.Day.DayNumber >= LongAwayDays;
        var earlier = journal.Entries.Skip(Latest is null ? 0 : 1).ToList();
        Rows.Keep(Earlier, earlier.Take(showAll ? int.MaxValue : away ? ManyEntries : FewEntries).Select(Row).ToList(), r => r.Shows);
        EarlierHeading = away ? "The story so far" : "Earlier";
        HasMoreEarlier = Earlier.Count < earlier.Count;
        var people = Person.In(journal.Entries);
        Rows.Keep(People, people.Select(p => new PersonViewModel(this, p.Name, Same(p.Name, person))).ToList(), p => p.Shows);
        Rows.Keep(PersonLines, people.FirstOrDefault(p => Same(p.Name, person))?.Entries.Select(Row).ToList() ?? [], r => r.Shows);
        var named = Recap is null ? [] : Named(last!).ToHashSet();   // not Except, which also merges two rows that are alike
        Rows.Keep(Lately, (last?.Day ?? latest?.Date) is { } since ? Reached(since, DateOnly.MaxValue).Select(r => r.Row).Where(r => !named.Contains(r)).Take(MostLately).ToList() : [], r => r);
        (NoLists, NoPages, NoReference, NoNotes) = (nowPlaying.Playthrough.Lists.Count == 0, !pages.HasPages, !reference.HasItems, !notes.HasNotes);
        (NoApps, NoLookups) = (!apps.HasApps, !nowPlaying.Look.HasAddress);
        ShowsParts = new[] { NoLists, NoPages, NoReference, NoNotes }.Count(none => !none) < 3;
        Problems = string.Join("\n", new[] { nowPlaying.Playthrough.DescribeProblems() }.Concat(journal.Problems).Where(p => p is not null)) is { Length: > 0 } text ? text : null;
        OnPropertyChanged(string.Empty);
    }

    private static bool Same(string a, string? b) => string.Equals(a, b, StringComparison.OrdinalIgnoreCase);

    private JournalRowViewModel Row(JournalEntry entry) => new(this, entry, entry.Date is { } day ? Capital(When.Day(day, Today)) : "No date");

    private static string Capital(string text) => text.Length == 0 ? text : char.ToUpper(text[0]) + text[1..];

    /// <summary>Without a record of when it was played, the dates in the files say something.</summary>
    private PlaySession? Guess(DateOnly before)
    {
        var state = nowPlaying.Playthrough.Progress;
        var day = state.Dates.Values.Concat(state.Entries.Select(e => e.Date).Concat(journal.Entries.Select(e => e.Date)).OfType<DateOnly>())
            .Where(d => d < before).DefaultIfEmpty(DateOnly.MinValue).Max();
        return day == DateOnly.MinValue ? null : new PlaySession(day.ToDateTime(TimeOnly.MinValue), day.ToDateTime(TimeOnly.MaxValue), Written: journal.Entries.Any(e => e.Date == day));
    }

    /// <summary>What was finished and got in some days, latest first.</summary>
    private IEnumerable<(LatelyRow Row, bool Finished)> Reached(DateOnly from, DateOnly to)
    {
        var playthrough = nowPlaying.Playthrough;
        var finished = playthrough.FinishedGoals.Select(goal => (Name: goal.Definition.Title, goal.Progress?.Date, Finished: true));
        var got = playthrough.Progress.Held.Select(n => (Name: n.Label, Date: playthrough.Progress.DateOf(n), Finished: false));
        return finished.Concat(got).Where(x => x.Date >= from && x.Date <= to).OrderByDescending(x => x.Date)
            .Select(x => (new LatelyRow(x.Name, When.Day(x.Date!.Value, Today), x.Date.Value), x.Finished));
    }

    private List<(LatelyRow Row, bool Finished)> ReachedIn(PlaySession session) => Reached(session.Day, DateOnly.FromDateTime(session.End)).ToList();

    /// <summary>What the recap of a session names, rather than only counts.</summary>
    private IEnumerable<LatelyRow> Named(PlaySession session) => ReachedIn(session).GroupBy(r => r.Finished).SelectMany(g => g.Take(MostListed)).Select(r => r.Row);

    private string Told(PlaySession session)
    {
        var reached = ReachedIn(session);
        var parts = new List<string>();
        if (reached.Any(r => r.Finished)) parts.Add("finished " + Listed(reached.Where(r => r.Finished).Select(r => r.Row.Name).ToList()));
        if (reached.Any(r => !r.Finished)) parts.Add("got " + Listed(reached.Where(r => !r.Finished).Select(r => r.Row.Name).ToList()));
        if (!string.IsNullOrWhiteSpace(session.PageTitle)) parts.Add($"had {session.PageTitle} open");
        return parts.Count == 0 ? "Nothing was written down that time." : $"You {Joined(parts, parts.Count > 2 ? ", and " : " and ")}.";
    }

    private static string Listed(IReadOnlyList<string> names, int most = MostListed) =>
        names.Count <= most ? Joined(names, " and ") : $"{string.Join(", ", names.Take(most))} and {names.Count - most} more";

    private static string Joined(IReadOnlyList<string> parts, string beforeLast) =>
        parts.Count < 2 ? string.Concat(parts) : string.Join(", ", parts.SkipLast(1)) + beforeLast + parts[^1];

    private void ShowGoals(string game)
    {
        var playthrough = nowPlaying.Playthrough;
        var goals = playthrough.ActiveGoals.Select(goal => (Goal: goal, Share: goal.GetCompletion())).OrderByDescending(g => g.Share ?? -1).ToList();
        // The one opened up stays while it's being ticked off, also when another gets closer.
        var at = Top is null ? -1 : goals.FindIndex(g => g.Goal.Id == Top.Id);
        if (goals.Count == 0) Top = null;
        else
        {
            var goal = goals[Math.Max(0, at)].Goal;
            if (at < 0) Top = new TopGoalViewModel(lists, goal);
            Top!.Update(goal, game);
            goals.RemoveAt(Math.Max(0, at));
        }
        Rows.Keep(Goals, goals.Take(MostGoals - 1).Select(g => new GoalViewModel(g.Goal.List.Definition.File, g.Goal.Definition.Title, Detail(g.Goal), g.Share ?? 0, () => lists.OpenGoal(g.Goal))).ToList(), g => g.Shows);
        (NoGoalsHeading, NoGoalsText) = playthrough.IsIdle() ? ("What do you want to work on?", "Everything on your lists is for later. Start one and it shows here, with what it still needs.") : playthrough.Goals.Count > 0 ? ("Nothing left to work toward", "Everything on your lists is done.")
            : ("What are you after?", "A list keeps track of it: a build, an unlock, a quest. " + (pages.HasPages ? "" : "A page keeps a guide or a map one click away."));
    }

    /// <summary>What to open first: where the last page was, else the game's first page.</summary>
    private void ShowOpenButton(PlaySession? now)
    {
        var from = last?.PageUrl is not null ? last : now?.PageUrl is not null ? now : null;
        var first = pages.Pages.FirstOrDefault(p => !p.IsLinked);
        opens = from is not null ? () => messenger.Send(new AddressWanted(from.PageTitle, from.PageUrl!, from.PageHome)) : first is not null ? () => messenger.Send(new PageWanted(first)) : null;
        var title = from is not null ? from.PageTitle : first?.Title;
        LastPage = opens is null ? null : "Open " + (string.IsNullOrWhiteSpace(title) ? "the last page" : title);
        note = notes.Notes.OrderByDescending(n => Edited(n.Path)).FirstOrDefault();
    }

    private Action? opens;
    private NoteItem? note;

    /// <summary>The note edited last, which opens beside home.</summary>
    public string? LatestNote => note?.Title;
    public bool HasApps => apps.HasApps;
    [RelayCommand] private void OpenLatestNote() { if (note is not null) messenger.Send(new NoteWanted(note.Path)); }
    [RelayCommand] private Task StartApps() => apps.LaunchAllAsync();
    [RelayCommand] private Task NewList() => lists.NewListWith(null);

    private static DateTime Edited(string path) => File.GetLastWriteTime(path);   // a file that's gone gives a date long ago

    private string Detail(Goal goal)
    {
        var needs = goal.GetTotals();
        if (needs.Count == 0) return "Something to do";
        var missing = needs.Select(n => (n.Item.Name, Count: n.Total, Left: n.Total - n.Have)).Where(n => n.Left > 0).ToList();
        if (missing.Count == 0) return "Has everything";
        return (needs.Count > 1 ? $"{needs.Count - missing.Count} of {needs.Count} · " : "") + "Needs " + Listed(missing.Select(n => n.Count > 1 ? $"{n.Left} {n.Name}" : n.Name).ToList());
    }

    public void ShowPerson(string? name)
    {
        person = name;
        Refresh();
    }

    [RelayCommand]
    private void ShowAllEarlier()
    {
        showAll = true;
        Refresh();
    }

    [RelayCommand]
    private void OpenLastPage()
    {
        opens?.Invoke();
    }

    // ---- the journal ----

    private void KeepDrafts()
    {
        if (shownFor is not { } key) return;
        LastBox.Day = LastBox.Draft is null ? null : LastBox.Day ?? last?.Day;
        NowBox.Day = NowBox.Draft is null ? null : plays.FindRecord(key).Now(clock())?.Day ?? Today;
        plays.SetRecord(key, plays.FindRecord(key) with { LastDraft = LastBox.Draft, NowDraft = NowBox.Draft });
    }

    private void Save(JournalBoxViewModel box, bool aboutLast)
    {
        if (shownFor is not { } key || box.Draft is not { } draft) return;
        // Writing about now is playing too, even when nothing else was opened.
        var record = aboutLast ? plays.FindRecord(key) : plays.FindRecord(key).Active(clock());
        var about = aboutLast ? record.Last(clock()) : record.Current!;
        var day = aboutLast ? draft.Day ?? last?.Day ?? Today : about!.Day;
        if (about?.Day != day) about = null;   // left over from before the sessions that are kept
        var entry = new JournalEntry(day, draft.Happened, draft.Next);
        if (!Do(j => j.Add(entry), "Saved to the journal", j =>
            {
                j.Remove(entry);
                // The text goes back where it was typed, before anything typed since.
                var since = box.Draft;
                string Both(string was, string? now) => string.Join("\n", new[] { was, now ?? "" }.Where(t => t.Length > 0));
                box.Load(new Draft(Both(draft.Happened, since?.Happened), Both(draft.Next, since?.Next), day));
                plays.SetRecord(key, Marked(plays.FindRecord(key), about, about?.Written ?? false));
                KeepDrafts();
            })) return;
        plays.SetRecord(key, Marked(record, about, true));
        box.Load(null);
        KeepDrafts();
        Refresh();
    }

    /// <summary>The record with one of its sessions marked as written about, or not.</summary>
    private static PlayRecord Marked(PlayRecord record, PlaySession? session, bool written) =>
        session is null ? record
        : record.Current?.Start == session.Start ? record with { Current = record.Current with { Written = written } }
        : record.Previous?.Start == session.Start ? record with { Previous = record.Previous with { Written = written } }
        : record;

    public async Task Edit(JournalEntry entry)
    {
        var (typed, problem) = ((entry.Happened, entry.Next), (string?)null);
        while (JournalDialogs is not null && await JournalDialogs.EditJournal(typed.Happened, typed.Next, problem) is { } text)
        {
            var changed = entry with { Happened = JournalEntry.Clean(text.Happened), Next = JournalEntry.Clean(text.Next) };
            if (changed == entry || Do(j => j.Update(entry, changed), "Changed the entry", j => j.Update(changed, entry))) break;
            // Ask again with what was typed, rather than losing it.
            (typed, problem) = (text, status.Message);
            status.Message = null;
        }
        Refresh();
    }

    public void Delete(JournalEntry entry)
    {
        var at = -1;
        Do(j => at = j.Remove(entry), "Deleted the entry", j => j.Restore(entry, at));
        Refresh();
    }

    private bool Do(Action<JournalFile> change, string said, Action<JournalFile>? undoWith)
    {
        if (nowPlaying.Game is not { } game || nowPlaying.Folder?.Folder is not { } playthrough || nowPlaying.Key != shownFor) return false;
        try { change(new JournalFile(game.FolderPath, playthrough)); }
        catch (GameChangedException) { status.Message = "That entry changed outside Sidecar, so nothing was done. Open it again to see how it is now."; return false; }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException or ArgumentException or YamlPatchException) { status.Message = e.Message; return false; }
        (Notice, undo) = (said, undoWith);
        if (said.Length > 0) Said?.Invoke(said, CanUndo);
        return true;
    }

    [RelayCommand]
    private void Undo()
    {
        if (undo is not { } back) return;
        if (Do(back, "", null)) ClearNotice();
        Refresh();
    }

    private void ClearNotice() => (undo, Notice) = (null, null);   // the notice last: it tells that the way back is gone
}
