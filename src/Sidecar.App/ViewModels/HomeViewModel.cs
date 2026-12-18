using System.Collections.ObjectModel;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using Sidecar.App.Services;
using Sidecar.Core.Config;
using Sidecar.Core.Journals;
using Sidecar.Core.Lists;
using Sidecar.Core.Notes;
using Sidecar.Core.Yaml;

namespace Sidecar.App.ViewModels;

/// <summary>
/// Where a game opens: what happened last time, what's next, the goals closest to done, and tiles to get
/// going. Everything is worked out again on each refresh; what's being typed stays, and so do rows that still hold.
/// </summary>
public sealed partial class HomeViewModel : ObservableObject
{
    private const int FewEntries = 3, ManyEntries = 8, MostGoals = 4, MostLinks = 3, MostLately = 6, LongAwayDays = 14;

    private readonly MainViewModel main;
    private readonly PlaySessions plays;
    private readonly Func<DateTime> clock;
    private Journal journal = new([], []);
    private PlaySession? last;
    private string? shownFor;   // the playthrough the boxes and the Undo belong to
    private string? person;
    private bool showAll;
    private Action<JournalFile>? undo;

    public HomeViewModel(MainViewModel main, PlaySessions plays, Func<DateTime> clock)
    {
        (this.main, this.plays, this.clock) = (main, plays, clock);
        LastBox = new JournalBoxViewModel(box => Save(box, aboutLast: true), KeepDrafts);
        NowBox = new JournalBoxViewModel(box => Save(box, aboutLast: false), KeepDrafts);
    }

    private ListsViewModel Lists => main.Lists;
    private DateOnly Today => DateOnly.FromDateTime(clock());

    public string Title { get; private set; } = "";
    public string Played { get; private set; } = "";

    /// <summary>The latest entry, when it covers the last session.</summary>
    public JournalRowViewModel? Latest { get; private set; }
    /// <summary>What Sidecar can tell about a session nothing was written about.</summary>
    public string? Recap { get; private set; }
    public bool HasLast => Latest is not null || Recap is not null;
    public bool HasNextCard => Latest?.HasNext == true || LastPage is not null;
    public string? LastPage { get; private set; }
    public bool ShowsLastBox { get; private set; }
    public string LastBoxHeading { get; private set; } = "";
    public bool ShowsNowBox { get; private set; }
    public JournalBoxViewModel LastBox { get; }
    public JournalBoxViewModel NowBox { get; }

    public ObservableCollection<GoalViewModel> Goals { get; } = [];
    public ObservableCollection<TileViewModel> Tiles { get; } = [];
    public ObservableCollection<JournalRowViewModel> Earlier { get; } = [];
    public string EarlierHeading { get; private set; } = "";
    public bool HasMoreEarlier { get; private set; }
    public ObservableCollection<PersonViewModel> People { get; } = [];
    public ObservableCollection<JournalRowViewModel> PersonLines { get; } = [];
    public ObservableCollection<LatelyRow> Lately { get; } = [];
    public string? Problems { get; private set; }
    public bool HasGoals => Goals.Count > 0;
    public bool HasTiles => Tiles.Count > 0;
    public bool HasEarlier => Earlier.Count > 0;
    public bool HasPeople => People.Count > 0;
    public bool HasLately => Lately.Count > 0;
    public bool IsNew => !HasTiles && !HasGoals;

    [ObservableProperty] private string? notice;

    // ---- showing ----

    public void Refresh()
    {
        if (Lists.Key is not { } key || Lists.PlaythroughFolder is not { } playthrough || main.SelectedGame is not { } game) return;
        var record = plays.For(key);
        if (shownFor != key)
        {
            shownFor = key;
            (person, showAll) = (null, false);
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
        Played = string.Join(" · ", new[] { last is null ? null : $"Last played {When.Ago(last.Day, Today)}", Lists.HasSeveral ? Lists.Playthrough?.Name : null }.Where(s => s is not null));
        var row = covered && latest is not null ? Row(latest) : null;
        if (row is null || Latest?.Shows.Equals(row.Shows) != true) Latest = row;
        Recap = covered || !journal.Readable ? null : Told(last!);
        LastPage = last?.PageUrl is null ? null : "Open " + (string.IsNullOrWhiteSpace(last.PageTitle) ? "the last page" : last.PageTitle);
        // What's typed is never hidden, also when its session has been covered or isn't the last one anymore.
        ShowsLastBox = journal.Readable && !covered || LastBox.Draft is not null;
        ShowsNowBox = journal.Readable && (covered || now is not null) || NowBox.Draft is not null;
        LastBoxHeading = LastBox.Draft?.Day is { } about && about != last?.Day ? $"Not saved yet, about {When.Day(about, Today)}" : "Anything to add about last time?";

        ShowGoalsAndTiles();
        var away = last is not null && Today.DayNumber - last.Day.DayNumber >= LongAwayDays;
        var earlier = journal.Entries.Skip(Latest is null ? 0 : 1).ToList();
        Rows.Keep(Earlier, earlier.Take(showAll ? int.MaxValue : away ? ManyEntries : FewEntries).Select(Row).ToList(), r => r.Shows);
        EarlierHeading = away ? "The story so far" : "Earlier";
        HasMoreEarlier = Earlier.Count < earlier.Count;
        var people = Person.In(journal.Entries);
        Rows.Keep(People, people.Select(p => new PersonViewModel(this, p.Name, Same(p.Name, person))).ToList(), p => p.Shows);
        Rows.Keep(PersonLines, people.FirstOrDefault(p => Same(p.Name, person))?.Entries.Select(Row).ToList() ?? [], r => r.Shows);
        Rows.Keep(Lately, (last?.Day ?? latest?.Date) is { } since ? Reached(since, DateOnly.MaxValue).Select(r => r.Row).Take(MostLately).ToList() : [], r => r);
        Problems = string.Join("\n", new[] { Lists.Problem }.Concat(journal.Problems).Where(p => p is not null)) is { Length: > 0 } text ? text : null;
        OnPropertyChanged(string.Empty);
    }

    private static bool Same(string a, string? b) => string.Equals(a, b, StringComparison.OrdinalIgnoreCase);

    private JournalRowViewModel Row(JournalEntry entry) => new(this, entry, entry.Date is { } day ? Capital(When.Day(day, Today)) : "No date");

    private static string Capital(string text) => text.Length == 0 ? text : char.ToUpper(text[0]) + text[1..];

    /// <summary>Without a record of when it was played, the dates in the files say something.</summary>
    private PlaySession? Guess(DateOnly before)
    {
        var state = Lists.Track.State;
        var day = state.Dates.Values.Concat(state.Entries.Select(e => e.Date).Concat(journal.Entries.Select(e => e.Date)).OfType<DateOnly>())
            .Where(d => d < before).DefaultIfEmpty(DateOnly.MinValue).Max();
        return day == DateOnly.MinValue ? null : new PlaySession(day.ToDateTime(TimeOnly.MinValue), day.ToDateTime(TimeOnly.MaxValue), Written: journal.Entries.Any(e => e.Date == day));
    }

    /// <summary>What was finished and got in some days, latest first.</summary>
    private IEnumerable<(LatelyRow Row, bool Finished)> Reached(DateOnly from, DateOnly to)
    {
        var track = Lists.Track;
        var finished = track.Lists.SelectMany(l => l.Entries.Where(e => track.IsFinished(l, e)).Select(e => (Name: e.Title, track.ProgressOf(l, e)?.Date, Finished: true)));
        var got = track.State.Held.Select(n => (Name: n, Date: track.State.DateOf(n), Finished: false));
        return finished.Concat(got).Where(x => x.Date >= from && x.Date <= to).OrderByDescending(x => x.Date)
            .Select(x => (new LatelyRow(x.Name, When.Day(x.Date!.Value, Today), x.Date.Value), x.Finished));
    }

    private string Told(PlaySession session)
    {
        var reached = Reached(session.Day, DateOnly.FromDateTime(session.End)).ToList();
        var parts = new List<string>();
        if (reached.Any(r => r.Finished)) parts.Add("finished " + Listed(reached.Where(r => r.Finished).Select(r => r.Row.Name).ToList()));
        if (reached.Any(r => !r.Finished)) parts.Add("got " + Listed(reached.Where(r => !r.Finished).Select(r => r.Row.Name).ToList()));
        if (!string.IsNullOrWhiteSpace(session.PageTitle)) parts.Add($"had {session.PageTitle} open");
        return parts.Count == 0 ? "Nothing was written down that time." : $"You {Joined(parts, parts.Count > 2 ? ", and " : " and ")}.";
    }

    private static string Listed(IReadOnlyList<string> names, int most = 3) =>
        names.Count <= most ? Joined(names, " and ") : $"{string.Join(", ", names.Take(most))} and {names.Count - most} more";

    private static string Joined(IReadOnlyList<string> parts, string beforeLast) =>
        parts.Count < 2 ? string.Concat(parts) : string.Join(", ", parts.SkipLast(1)) + beforeLast + parts[^1];

    private void ShowGoalsAndTiles()
    {
        var track = Lists.Track;
        var goals = track.Unfinished().Select(u => (u.List, u.Entry, Share: track.Share(u.Entry))).OrderByDescending(g => g.Share ?? -1).Take(MostGoals).ToList();
        Rows.Keep(Goals, goals.Select(g => new GoalViewModel(g.List.File, g.Entry.Title, Detail(g.List, g.Entry), g.Share ?? 0, () => Lists.ShowList(g.List.File, g.Entry.Title))).ToList(), g => g.Shows);

        var tiles = new List<TileViewModel>();
        var pages = main.Pages.Where(p => !p.IsLinked).ToList();
        foreach (var page in pages)
            tiles.Add(new TileViewModel(TileKind.Page, page.Title, last?.PageHome == page.Url.AbsoluteUri ? "Opened last time" : page.Url.Host.StartsWith("www.") ? page.Url.Host[4..] : page.Url.Host, page, () => main.OpenPage(page), page.Url.Host));
        tiles.AddRange(goals.SelectMany(g => g.Entry.Links.Concat(g.Entry.Needs.Where(n => track.Have(n.Name) < n.Count).SelectMany(n => n.Links)).Select(l => (Link: l, g.Entry.Title)))
            .Where(l => pages.All(p => p.Url.AbsoluteUri != l.Link.Url)).DistinctBy(l => l.Link.Url).Take(MostLinks)
            .Select(l => new TileViewModel(TileKind.Page, l.Link.Label, "From " + l.Title, l.Link.Url, () => Lists.Open(l.Link), Uri.TryCreate(l.Link.Url, UriKind.Absolute, out var url) ? url.Host : null)));
        if (main.Notes.Notes.Select(n => (Note: n, Edited: Edited(n.Path))).OrderByDescending(n => n.Edited).FirstOrDefault() is { Note: { } note, Edited: var edited })
            tiles.Add(new TileViewModel(TileKind.Note, note.Title, $"Note, edited {When.Day(DateOnly.FromDateTime(edited), Today)}", note, () => main.OpenNote(note)));
        if (main.HasApps) tiles.Add(new TileViewModel(TileKind.Apps, "Start my apps", string.Join(", ", main.Apps.Select(a => a.Name)), "apps", () => _ = main.LaunchAllAsync()));
        Rows.Keep(Tiles, tiles, t => t.Shows);
    }

    private static DateTime Edited(string path) => File.GetLastWriteTime(path);   // a file that's gone gives a date long ago

    private string Detail(GameList list, ListEntry entry)
    {
        var track = Lists.Track;
        var needs = track.OwnNeeds(entry);
        if (needs.Count == 0) return Lists.StageLabel(list, entry) ?? "Something to do";
        var missing = needs.Select(n => (n.Name, n.Count, Left: n.Count - track.Have(n.Name))).Where(n => n.Left > 0).ToList();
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
        if (last?.PageUrl is { } url) main.OpenAddress(last.PageTitle, url, last.PageHome);
    }

    // ---- the journal ----

    private void KeepDrafts()
    {
        if (shownFor is not { } key) return;
        LastBox.Day = LastBox.Draft is null ? null : LastBox.Day ?? last?.Day;
        NowBox.Day = NowBox.Draft is null ? null : plays.For(key).Now(clock())?.Day ?? Today;
        plays.Set(key, plays.For(key) with { LastDraft = LastBox.Draft, NowDraft = NowBox.Draft });
    }

    private void Save(JournalBoxViewModel box, bool aboutLast)
    {
        if (shownFor is not { } key || box.Draft is not { } draft) return;
        // Writing about now is playing too, even when nothing else was opened.
        var record = aboutLast ? plays.For(key) : plays.For(key).Active(clock());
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
                plays.Set(key, Marked(plays.For(key), about, about?.Written ?? false));
                KeepDrafts();
            })) return;
        plays.Set(key, Marked(record, about, true));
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
        while (main.Dialogs is not null && await main.Dialogs.EditJournal(typed.Happened, typed.Next, problem) is { } text)
        {
            var changed = entry with { Happened = JournalEntry.Clean(text.Happened), Next = JournalEntry.Clean(text.Next) };
            if (changed == entry || Do(j => j.Update(entry, changed), "Changed the entry", j => j.Update(changed, entry))) break;
            // Ask again with what was typed, rather than losing it.
            (typed, problem) = (text, main.StatusMessage);
            main.StatusMessage = null;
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
        if (main.SelectedGame is not { } game || Lists.PlaythroughFolder is not { } playthrough || Lists.Key != shownFor) return false;
        try { change(new JournalFile(game.FolderPath, playthrough)); }
        catch (GameChangedException) { main.StatusMessage = "That entry changed outside Sidecar, so nothing was done. Open it again to see how it is now."; return false; }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException or ArgumentException or YamlPatchException) { main.StatusMessage = e.Message; return false; }
        (Notice, undo) = (said, undoWith);
        return true;
    }

    [RelayCommand]
    private void Undo()
    {
        if (undo is not { } back) return;
        if (Do(back, "", null)) ClearNotice();
        Refresh();
    }

    [RelayCommand]
    private void ClearNotice() => (Notice, undo) = (null, null);
}
