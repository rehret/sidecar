namespace Sidecar.Core.Lists;

/// <summary>What the lists and the progress add up to. Works on what was read; changes go through ListEditor.</summary>
public sealed class Tracker
{
    private readonly Dictionary<EntryId, EntryProgress> progress = [];
    private readonly HashSet<string> usedUp = [];
    private readonly HashSet<string> sectioned = new(StringComparer.OrdinalIgnoreCase);
    private readonly Dictionary<string, IReadOnlyList<string>> cards;
    private readonly Dictionary<string, (GameList List, ListEntry Entry)> goalOf = new(StringComparer.OrdinalIgnoreCase);

    /// <param name="cards">The ids of the game's reference cards, each with the ids it includes.</param>
    public Tracker(IReadOnlyList<GameList> lists, Progress state, IReadOnlyDictionary<string, IReadOnlyList<string>>? cards = null)
    {
        Lists = lists;
        State = state;
        this.cards = new(cards ?? new Dictionary<string, IReadOnlyList<string>>(), StringComparer.OrdinalIgnoreCase);
        foreach (var p in state.Entries)
        {
            progress[new EntryId(p.List, p.Title)] = p;
            if (p.Working is not null) sectioned.Add(p.List);
        }
        foreach (var list in lists)
            foreach (var entry in list.Entries)
            {
                if (entry.Card is { } card) goalOf.TryAdd(card, (list, entry));
            }
        // One name is one thing across the game; if entries disagree about its kind, it counts as used up.
        foreach (var need in SharedNeeds().Where(n => n.UsedUp)) usedUp.Add(Names.Key(need.Name));
    }

    public IReadOnlyList<GameList> Lists { get; }
    public Progress State { get; }

    /// <summary>Parts belong to their entry, so their names say nothing about others.</summary>
    private IEnumerable<Need> SharedNeeds() => Lists.SelectMany(l => l.Entries).SelectMany(e => e.Needs).Where(n => !n.Part);

    /// <summary>The amounts together, stopping at the largest number there is.</summary>
    private static int Sum(IEnumerable<int> amounts) => (int)Math.Min(int.MaxValue, amounts.Sum(n => (long)n));

    public int Have(NeedRef need) => State.Of(need);

    private GameList? ListOf(ListEntry entry) => Lists.FirstOrDefault(l => string.Equals(l.File, entry.List, StringComparison.OrdinalIgnoreCase));

    public NeedRef RefOf(ListEntry entry, Need need) => need.Part ? new NeedRef(need.Name, entry.List, entry.Title) : need.Name;

    /// <summary>True or false for a name some entry already needs, null for a new one.</summary>
    public bool? IsUsedUp(string name) =>
        usedUp.Contains(Names.Key(name)) ? true : SharedNeeds().Any(n => Names.Same(n.Name, name)) ? false : null;

    /// <summary>The same for one entry's need, which can be a part.</summary>
    public bool IsUsedUp(Need need) => need.Part ? need.UsedUp : usedUp.Contains(Names.Key(need.Name));

    public EntryProgress? ProgressOf(GameList list, ListEntry entry) => progress.GetValueOrDefault(new EntryId(list.File, entry.Title));

    /// <summary>The entry's place in its list's stages; -1 when its stage isn't one of them anymore. The first when nothing is recorded.</summary>
    public int StageOf(GameList list, ListEntry entry)
    {
        if (ProgressOf(list, entry) is not { } p) return 0;
        if (p.Stage is null) return p.Done ? list.Stages.Count - 1 : 0;
        return list.Stages.ToList().FindIndex(s => Names.Same(s, p.Stage));
    }

    /// <summary>In the last stage, or ticked in a list without stages.</summary>
    public bool IsFinished(GameList list, ListEntry entry) =>
        ProgressOf(list, entry) is { } p && (list.Stages.Count == 0 ? p.Done : StageOf(list, entry) == list.Stages.Count - 1);

    public IEnumerable<(GameList List, ListEntry Entry)> Unfinished() =>
        Lists.SelectMany(l => l.Entries.Where(e => !IsFinished(l, e)).Select(e => (l, e)));

    // ---- what's being worked on ----

    /// <summary>Whether one of the list's goals was ever started. Until then everything in it is open.</summary>
    public bool HasSections(GameList list) => sectioned.Contains(list.File);

    public GoalPlace PlaceOf(GameList list, ListEntry entry) =>
        IsFinished(list, entry) ? GoalPlace.Finished : !HasSections(list) ? GoalPlace.Open
        : ProgressOf(list, entry)?.Working == true ? GoalPlace.Working : GoalPlace.Later;

    /// <summary>What counts now: every unfinished goal, less the ones for later.</summary>
    public IEnumerable<(GameList List, ListEntry Entry)> Active() => Unfinished().Where(u => PlaceOf(u.List, u.Entry) != GoalPlace.Later);

    // ---- needs ----

    /// <summary>What one entry needs. Something it requires and would also like more of counts as required.</summary>
    public IReadOnlyList<OwnNeed> OwnNeeds(ListEntry entry) =>
        entry.Needs.GroupBy(n => RefOf(entry, n)).Select(g =>
        {
            var nice = g.All(n => n.Nice);
            var counted = g.Where(n => n.Nice == nice).Select(n => n.Count);
            var spent = g.Key.IsPart ? g.Any(n => n.UsedUp) : usedUp.Contains(g.Key.Key);
            return new OwnNeed(g.Key, spent ? Sum(counted) : counted.Max(), spent, nice);
        }).ToList();

    public IReadOnlyList<OwnNeed> Required(ListEntry entry) => OwnNeeds(entry).Where(n => !n.Nice).ToList();

    /// <summary>The goals it includes that have to be finished first. One that was put in Later doesn't hold it up, nor does one that includes this one in turn.</summary>
    public IReadOnlyList<GoalNode> WaitsFor(ListEntry entry) =>
        ListOf(entry) is { } list ? Counted(NodeOf(list, entry)).Where(n => n.Entry is not null && !IsFinished(n.List!, n.Entry)
            && !Counted(NodeOf(n.List!, n.Entry)).Any(m => m.List?.File == list.File && Names.Same(m.Entry!.Title, entry.Title))).ToList() : [];

    /// <summary>Nothing it needs or includes is in the way of finishing it. So too when there's nothing of either.</summary>
    public bool CanFinish(ListEntry entry) => Required(entry).All(n => Have(n.Need) >= n.Count) && WaitsFor(entry).Count == 0;

    /// <summary>Takes something, and all of that is there.</summary>
    public bool IsReady(ListEntry entry) => CanFinish(entry)
        && (Required(entry).Count > 0 || ListOf(entry) is { } list && Counted(NodeOf(list, entry)).Any(n => n.Entry is not null));

    /// <summary>Whether an entry has what it needs of something. A finished one has what it required, whatever is held since.</summary>
    public bool IsMet(GameList list, ListEntry entry, OwnNeed need) =>
        !IsFinished(list, entry) ? Have(need.Need) >= need.Count : !need.Nice || Unspent(list, entry, need) == 0;

    /// <summary>What a finished entry still takes of a nice to have.</summary>
    private int Unspent(GameList list, ListEntry entry, OwnNeed need) => !need.UsedUp ? Have(need.Need) >= need.Count ? 0 : need.Count
        : Math.Max(0, need.Count - Sum(ProgressOf(list, entry)?.Spent.Where(s => Names.Same(s.Name, need.Name)).Select(s => s.Amount) ?? []));

    /// <summary>How far along an entry's needs are, with those of what it includes, from 0 to 1: the average over them, so 7 of 8 counts as 7/8. None without needs.</summary>
    public double? Share(ListEntry entry) =>
        ListOf(entry) is { } list && Total(NodeOf(list, entry)) is { Count: > 0 } needs ? needs.Average(n => n.Total == 0 ? 1 : (double)n.Have / n.Total) : null;

    /// <summary>
    /// What's required for a goal and for everything it includes: kept things count once at the highest amount,
    /// used-up amounts add up. One that's for later is left out, unless the goal itself is.
    /// </summary>
    public IReadOnlyList<TotalNeed> Total(GoalNode node) =>
        Counted(node).Prepend(node).Where(n => n.Entry is not null)
            .SelectMany(n => Required(n.Entry!).Select(need => (need, Finished: IsFinished(n.List!, n.Entry!)))).GroupBy(n => n.need.Need).Select(g =>
        {
            var done = g.Where(n => n.Finished).Select(n => n.need.Count);
            var held = Have(g.Key);
            if (!g.First().need.UsedUp) return new TotalNeed(g.Key, Math.Min(Math.Max(held, done.DefaultIfEmpty(0).Max()), g.Max(n => n.need.Count)), g.Max(n => n.need.Count));
            var total = Sum(g.Select(n => n.need.Count));
            return new TotalNeed(g.Key, (int)Math.Min(total, (long)Sum(done) + held), total);
        }).ToList();

    private sealed record Wanted(GameList List, ListEntry Entry, OwnNeed Need, int Amount, bool Finished);

    /// <summary>What every goal being worked on requires, or one with what it includes. Used-up amounts add up; for kept ones the highest counts.</summary>
    public IReadOnlyList<OpenNeed> Needs(EntryId? only = null) =>
        Gather(Among(only).Where(g => !IsFinished(g.List, g.Entry)).SelectMany(g => Required(g.Entry).Select(n => new Wanted(g.List, g.Entry, n, n.Count, false))), nice: false);

    /// <summary>
    /// What's nice to have for the same goals, also for finished ones until it's there. Something that a goal being
    /// worked on requires is left to <see cref="Needs"/>.
    /// </summary>
    public IReadOnlyList<OpenNeed> NiceToHave(EntryId? only = null)
    {
        var required = Active().SelectMany(g => Required(g.Entry)).Select(n => n.Need).ToHashSet();
        var goals = only is null ? Active().Concat(Lists.SelectMany(l => l.Entries.Where(e => IsFinished(l, e)).Select(e => (List: l, Entry: e)))) : Among(only);
        var wanted = goals.SelectMany(g => OwnNeeds(g.Entry).Where(n => n.Nice && !required.Contains(n.Need)).Select(n =>
            IsFinished(g.List, g.Entry) ? new Wanted(g.List, g.Entry, n, Unspent(g.List, g.Entry, n), true) : new Wanted(g.List, g.Entry, n, n.Count, false))).Where(w => w.Amount > 0);
        // For finished goals alone there's nothing left to say once it's there.
        return Gather(wanted, nice: true).Where(n => !n.Met || n.For.Count > n.ForFinished.Count).ToList();
    }

    /// <summary>What a finished goal still takes of a nice to have, or null for nothing.</summary>
    public OpenNeed? StillTakes(GameList list, ListEntry entry, NeedRef need) =>
        IsFinished(list, entry) && OwnNeeds(entry).FirstOrDefault(n => n.Need == need && n.Nice) is { } own && Unspent(list, entry, own) is var amount and > 0
            ? Gather([new Wanted(list, entry, own, amount, true)], nice: true)[0] : null;

    private IReadOnlyList<(GameList List, ListEntry Entry)> Among(EntryId? only)
    {
        if (only is null) return Active().ToList();
        var goal = Lists.SelectMany(l => l.Entries.Select(e => (List: l, Entry: e))).Where(g => new EntryId(g.List.File, g.Entry.Title) == only).Take(1).ToList();
        return goal.Concat(goal.SelectMany(g => Counted(NodeOf(g.List, g.Entry))).Where(n => n.Entry is not null).Select(n => (n.List!, n.Entry!))).ToList();
    }

    private List<OpenNeed> Gather(IEnumerable<Wanted> wanted, bool nice) => wanted.GroupBy(w => w.Need.Need).Select(g =>
    {
        var spent = g.Any(w => w.Need.UsedUp);
        var total = spent ? Sum(g.Select(w => w.Amount)) : g.Max(w => w.Amount);
        var written = g.SelectMany(w => w.Entry.Needs.Where(n => RefOf(w.Entry, n) == g.Key)).ToList();
        return new OpenNeed(g.Key, Have(g.Key), total, total > 1 || written.Any(n => n.Amount is not null), spent,
            written.SelectMany(n => n.Links).DistinctBy(l => l.Url).ToList(), g.Select(w => w.Entry.Title).Distinct().ToList())
        {
            Nice = nice,
            ForFinished = g.Where(w => w.Finished).Select(w => (w.List, w.Entry.Title, w.Amount)).ToList(),
        };
    }).ToList();

    // ---- one including another ----

    public GoalNode NodeOf(GameList list, ListEntry entry) => new(entry.Card is { } id && cards.ContainsKey(id) ? id : null, list, entry);

    /// <summary>A card, with the goal it has in this playthrough.</summary>
    public GoalNode NodeOfCard(string id) => goalOf.TryGetValue(id, out var goal) ? new GoalNode(id, goal.List, goal.Entry) : new GoalNode(id);

    public (GameList List, ListEntry Entry)? GoalOf(string? card) => card is not null && goalOf.TryGetValue(card, out var goal) ? goal : null;

    /// <summary>What it includes itself, not what those include.</summary>
    public IReadOnlyList<GoalNode> Smaller(GoalNode node)
    {
        var byCard = node.Card is { } id && cards.TryGetValue(id, out var ids) ? ids.Where(cards.ContainsKey).Select(NodeOfCard) : [];
        var byTitle = node.Entry?.Includes.Select(t => node.List!.Entries.FirstOrDefault(e => Names.Same(e.Title, t))).OfType<ListEntry>().Select(e => NodeOf(node.List!, e)) ?? [];
        return byCard.Concat(byTitle).Where(n => n != node).Distinct().ToList();
    }

    /// <summary>Everything it includes, at any depth. A loop written by hand ends where it started.</summary>
    public IReadOnlyList<GoalNode> AllSmaller(GoalNode node) => Walk(node, _ => true);

    /// <summary>What counts in its total.</summary>
    private IReadOnlyList<GoalNode> Counted(GoalNode node)
    {
        var all = node.Entry is null || PlaceOf(node.List!, node.Entry) == GoalPlace.Later;
        return Walk(node, n => all || n.Entry is null || PlaceOf(n.List!, n.Entry) != GoalPlace.Later);
    }

    private List<GoalNode> Walk(GoalNode from, Func<GoalNode, bool> into)
    {
        var seen = new HashSet<GoalNode> { from };
        var found = new List<GoalNode>();
        void Visit(GoalNode node)
        {
            foreach (var smaller in Smaller(node))
            {
                if (!into(smaller) || !seen.Add(smaller)) continue;
                found.Add(smaller);
                Visit(smaller);
            }
        }
        Visit(from);
        return found;
    }

    /// <summary>What includes it.</summary>
    public IReadOnlyList<GoalNode> Bigger(GoalNode node) =>
        Lists.SelectMany(l => l.Entries.Select(e => NodeOf(l, e))).Concat(cards.Keys.Select(NodeOfCard)).Distinct().Where(n => Smaller(n).Contains(node)).ToList();

    /// <summary>False for itself, and for something that includes it.</summary>
    public bool CanInclude(GoalNode bigger, GoalNode smaller) => bigger != smaller && !AllSmaller(smaller).Contains(bigger);

    // ---- what doesn't add up ----

    /// <summary>Names that some entries keep and others use up. They count as used up until that's settled.</summary>
    public IReadOnlyList<string> Disagreements() =>
        SharedNeeds().Where(n => !n.UsedUp && usedUp.Contains(Names.Key(n.Name))).Select(n => n.Name).DistinctBy(Names.Key).ToList();

    /// <summary>Cards that more than one goal here names. Only the first counts as the card's.</summary>
    public IReadOnlyList<(string Card, IReadOnlyList<(GameList List, ListEntry Entry)> Goals)> SharedCards() =>
        Lists.SelectMany(l => l.Entries.Select(e => (List: l, Entry: e))).Where(g => g.Entry.Card is not null)
            .GroupBy(g => g.Entry.Card!, StringComparer.OrdinalIgnoreCase).Where(g => g.Count() > 1).Select(g => (g.Key, (IReadOnlyList<(GameList, ListEntry)>)g.ToList())).ToList();

    /// <summary>Things had that nothing in this playthrough needs, perhaps renamed outside Sidecar.</summary>
    public IReadOnlyList<NeedRef> UnneededHave()
    {
        if (Lists.Any(l => !l.Readable)) return [];   // they may be needed there
        var needed = Lists.SelectMany(l => l.Entries).SelectMany(e => e.Needs.Select(n => RefOf(e, n))).ToHashSet();
        return State.Held.Where(n => !needed.Contains(n)).ToList();
    }

    /// <summary>Progress for lists that aren't there anymore.</summary>
    public IReadOnlyList<EntryProgress> Orphans() =>
        State.Entries.Where(p => !Lists.Any(l => string.Equals(l.File, p.List, StringComparison.OrdinalIgnoreCase))).ToList();

    /// <summary>Progress recorded for a list's entries that aren't in it anymore, perhaps renamed outside Sidecar.</summary>
    public IReadOnlyList<EntryProgress> Leftovers(GameList list) => !list.Readable ? [] :
        State.Entries.Where(p => string.Equals(p.List, list.File, StringComparison.OrdinalIgnoreCase)
            && !list.Entries.Any(e => Names.Same(e.Title, p.Title))).ToList();
}
