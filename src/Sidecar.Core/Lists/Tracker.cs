namespace Sidecar.Core.Lists;

/// <summary>
/// Answers questions about a playthrough's lists and progress, as read from its files: what's needed, what's
/// finished, what includes what. It never changes anything; changes go through ListEditor.
/// </summary>
public sealed class Tracker
{
    private readonly Dictionary<GoalId, GoalProgress> progressById = [];
    private readonly HashSet<string> usedUpNames = [];
    private readonly Dictionary<string, IReadOnlyList<string>> cards;

    private readonly Dictionary<string, (GoalList List, Goal Entry)> goalByCard =
        new(StringComparer.OrdinalIgnoreCase);

    /// <param name="cards">The ids of the game's reference cards, each with the ids of the cards it includes.</param>
    public Tracker(IReadOnlyList<GoalList> lists,
        Progress state,
        IReadOnlyDictionary<string, IReadOnlyList<string>>? cards = null)
    {
        Lists = lists;
        State = state;
        this.cards = new(cards ?? new Dictionary<string, IReadOnlyList<string>>(), StringComparer.OrdinalIgnoreCase);
        foreach (var progress in state.Entries) progressById[new GoalId(progress.List, progress.Title)] = progress;
        foreach (var list in lists)
        foreach (var entry in list.Entries)
        {
            if (entry.Card is { } card) goalByCard.TryAdd(card, (list, entry));
        }

        // A name means the same thing everywhere in the game. If any entry uses it up, it counts as used up for all of them.
        foreach (var need in GetSharedNeeds().Where(n => n.Consumed)) usedUpNames.Add(Names.Key(need.Name));
    }

    public IReadOnlyList<GoalList> Lists { get; }
    public Progress State { get; }

    /// <summary>Every need that isn't a part. A part belongs to its own entry, so its name doesn't affect other entries.</summary>
    private IEnumerable<Requirement> GetSharedNeeds() =>
        Lists.SelectMany(l => l.Entries).SelectMany(e => e.Needs).Where(n => !n.GoalSpecific);

    /// <summary>Adds the amounts, capping the result at int.MaxValue instead of overflowing.</summary>
    private static int SumCapped(IEnumerable<int> amounts) => (int)Math.Min(int.MaxValue, amounts.Sum(n => (long)n));

    public int GetAmountHeld(ItemKey need) => State.Of(need);

    private GoalList? FindList(Goal entry) =>
        Lists.FirstOrDefault(l => string.Equals(l.File, entry.List, StringComparison.OrdinalIgnoreCase));

    public ItemKey GetNeedRef(Goal entry, Requirement need) =>
        need.GoalSpecific ? new ItemKey(need.Name, entry.List, entry.Title) : need.Name;

    /// <summary>Whether a name is used up: true or false when some entry already needs it, null when none does.</summary>
    public bool? IsUsedUp(string name)
    {
        if (usedUpNames.Contains(Names.Key(name))) return true;
        if (GetSharedNeeds().Any(n => Names.Same(n.Name, name))) return false;
        return null;
    }

    /// <summary>Whether one entry's need is used up. A part decides that for itself.</summary>
    public bool IsUsedUp(Requirement need) =>
        need.GoalSpecific ? need.Consumed : usedUpNames.Contains(Names.Key(need.Name));

    public GoalProgress? FindProgress(GoalList list, Goal entry) =>
        progressById.GetValueOrDefault(new GoalId(list.File, entry.Title));

    public bool IsFinished(GoalList list, Goal entry) => FindProgress(list, entry)?.Place == GoalPlace.Finished;

    public IEnumerable<(GoalList List, Goal Entry)> GetUnfinishedGoals() =>
        Lists.SelectMany(l => l.Entries.Where(e => !IsFinished(l, e)).Select(e => (l, e)));

    // ---- what's being worked on ----

    /// <summary>A goal with no progress record counts as being worked on.</summary>
    public GoalPlace GetPlace(GoalList list, Goal entry) => FindProgress(list, entry)?.Place ?? GoalPlace.Working;

    /// <summary>Every goal that isn't finished or in Later.</summary>
    public IEnumerable<(GoalList List, Goal Entry)> GetActiveGoals() =>
        GetUnfinishedGoals().Where(goal => GetPlace(goal.List, goal.Entry) != GoalPlace.Later);

    // ---- needs ----

    /// <summary>What one entry needs, one row per thing. If the entry both requires something and lists it as nice to have, it counts as required.</summary>
    public IReadOnlyList<GoalRequirement> GetOwnNeeds(Goal entry) =>
        entry.Needs.GroupBy(n => GetNeedRef(entry, n)).Select(group =>
        {
            var nice = group.All(n => n.Optional);
            var amounts = group.Where(n => n.Optional == nice).Select(n => n.Count);
            var usedUp = group.Key.IsPart ? group.Any(n => n.Consumed) : usedUpNames.Contains(group.Key.Key);
            // Used-up amounts add up; for something kept, the highest amount is enough.
            return new GoalRequirement(group.Key, usedUp ? SumCapped(amounts) : amounts.Max(), usedUp, nice);
        }).ToList();

    public IReadOnlyList<GoalRequirement> GetRequiredNeeds(Goal entry) =>
        GetOwnNeeds(entry).Where(n => !n.Optional).ToList();

    /// <summary>
    /// The goals this one includes that have to be finished first. A goal in Later doesn't block it, and neither
    /// does a goal that includes this one in turn.
    /// </summary>
    public IReadOnlyList<GoalNode> FindBlockingGoals(Goal entry)
    {
        if (FindList(entry) is not { } list) return [];
        var blocking = new List<GoalNode>();
        foreach (var included in GetCountedIncludes(GetNode(list, entry)))
        {
            if (included.Entry is null || IsFinished(included.List!, included.Entry)) continue;
            var includesThisGoal = GetCountedIncludes(GetNode(included.List!, included.Entry))
                .Any(m => m.List?.File == list.File && Names.Same(m.Entry!.Title, entry.Title));
            if (!includesThisGoal) blocking.Add(included);
        }

        return blocking;
    }

    /// <summary>Whether everything it requires is held and nothing it includes blocks it. True when it requires and includes nothing.</summary>
    public bool CanFinish(Goal entry) =>
        GetRequiredNeeds(entry).All(n => GetAmountHeld(n.Item) >= n.Count) && FindBlockingGoals(entry).Count == 0;

    /// <summary>Whether it can be finished and has something to finish: a requirement, or a goal it includes.</summary>
    public bool IsReady(Goal entry)
    {
        if (!CanFinish(entry)) return false;
        if (GetRequiredNeeds(entry).Count > 0) return true;
        return FindList(entry) is { } list && GetCountedIncludes(GetNode(list, entry)).Any(n => n.Entry is not null);
    }

    /// <summary>Whether an entry has enough of a need. A finished entry keeps what it required, whatever is held now.</summary>
    public bool IsMet(GoalList list, Goal entry, GoalRequirement need)
    {
        if (!IsFinished(list, entry)) return GetAmountHeld(need.Item) >= need.Count;
        return !need.Optional || GetRemainingNiceAmount(list, entry, need) == 0;
    }

    /// <summary>How much more of a nice to have a finished entry still wants.</summary>
    private int GetRemainingNiceAmount(GoalList list, Goal entry, GoalRequirement need)
    {
        if (!need.Consumed) return GetAmountHeld(need.Item) >= need.Count ? 0 : need.Count;
        var spent = FindProgress(list, entry)?.Spent.Where(s => Names.Same(s.Name, need.Name)).Select(s => s.Amount) ??
                    [];
        return Math.Max(0, need.Count - SumCapped(spent));
    }

    /// <summary>
    /// How far along a goal is, from 0 to 1, counting the needs of the goals it includes too. It's the average over
    /// the needs, so having 7 of 8 of something counts as 7/8. Null when there are no needs.
    /// </summary>
    public double? GetCompletion(Goal entry)
    {
        if (FindList(entry) is not { } list) return null;
        var needs = GetTotalNeeds(GetNode(list, entry));
        if (needs.Count == 0) return null;
        return needs.Average(n => n.Total == 0 ? 1 : (double)n.Have / n.Total);
    }

    /// <summary>
    /// What a goal and everything it includes require, one row per thing. Goals in Later are left out, unless the goal
    /// itself is in Later.
    /// </summary>
    public IReadOnlyList<RequirementTotal> GetTotalNeeds(GoalNode node)
    {
        var goals = GetCountedIncludes(node).Prepend(node).Where(n => n.Entry is not null);
        var required = goals.SelectMany(goal =>
            GetRequiredNeeds(goal.Entry!).Select(need => (Need: need, Finished: IsFinished(goal.List!, goal.Entry!))));
        return required.GroupBy(r => r.Need.Item).Select(group =>
        {
            var finishedAmounts = group.Where(r => r.Finished).Select(r => r.Need.Count);
            var held = GetAmountHeld(group.Key);
            if (!group.First().Need.Consumed)
            {
                // Something kept is needed once, at the highest amount any goal asks for.
                var highest = group.Max(r => r.Need.Count);
                var have = Math.Min(Math.Max(held, finishedAmounts.DefaultIfEmpty(0).Max()), highest);
                return new RequirementTotal(group.Key, have, highest);
            }

            // Something used up adds up across goals, and what finished goals spent counts as had.
            var total = SumCapped(group.Select(r => r.Need.Count));
            return new RequirementTotal(group.Key, (int)Math.Min(total, (long)SumCapped(finishedAmounts) + held),
                total);
        }).ToList();
    }

    /// <summary>One goal's want of one thing, before the wants are combined into a row per thing.</summary>
    private sealed record Wanted(GoalList List, Goal Entry, GoalRequirement Need, int Amount, bool Finished);

    /// <summary>
    /// What the active goals require, one row per thing; or, given a goal, what it and the goals it includes require.
    /// Used-up amounts add up; for something kept, the highest amount counts.
    /// </summary>
    public IReadOnlyList<ItemShortfall> GetOpenNeeds(GoalId? only = null)
    {
        var wanted = GetGoalsToCount(only)
            .Where(goal => !IsFinished(goal.List, goal.Entry))
            .SelectMany(goal =>
                GetRequiredNeeds(goal.Entry).Select(n => new Wanted(goal.List, goal.Entry, n, n.Count, false)));
        return CombineIntoOpenNeeds(wanted, nice: false);
    }

    /// <summary>
    /// What's nice to have for the same goals, and for finished goals until they have it. Anything an active goal
    /// requires is left to <see cref="GetOpenNeeds"/>.
    /// </summary>
    public IReadOnlyList<ItemShortfall> GetOpenNiceToHaves(GoalId? only = null)
    {
        var required = GetActiveGoals().SelectMany(goal => GetRequiredNeeds(goal.Entry)).Select(n => n.Item)
            .ToHashSet();
        var finishedGoals =
            Lists.SelectMany(l => l.Entries.Where(e => IsFinished(l, e)).Select(e => (List: l, Entry: e)));
        var goals = only is null ? GetActiveGoals().Concat(finishedGoals) : GetGoalsToCount(only);
        var wanted = goals
            .SelectMany(goal =>
                GetOwnNeeds(goal.Entry).Where(n => n.Optional && !required.Contains(n.Item))
                    .Select(n => WantNiceToHave(goal.List, goal.Entry, n)))
            .Where(w => w.Amount > 0);
        // A row only for finished goals has nothing left to say once the thing is held.
        return CombineIntoOpenNeeds(wanted, nice: true).Where(n => !n.Met || n.For.Count > n.ForFinished.Count)
            .ToList();
    }

    private Wanted WantNiceToHave(GoalList list, Goal entry, GoalRequirement need) =>
        IsFinished(list, entry)
            ? new Wanted(list, entry, need, GetRemainingNiceAmount(list, entry, need), true)
            : new Wanted(list, entry, need, need.Count, false);

    /// <summary>How much of a nice to have a finished goal still wants, or null when it wants no more.</summary>
    public ItemShortfall? FindRemainingNiceToHave(GoalList list, Goal entry, ItemKey need)
    {
        if (!IsFinished(list, entry)) return null;
        if (GetOwnNeeds(entry).FirstOrDefault(n => n.Item == need && n.Optional) is not { } own) return null;
        var amount = GetRemainingNiceAmount(list, entry, own);
        if (amount <= 0) return null;
        return CombineIntoOpenNeeds([new Wanted(list, entry, own, amount, true)], nice: true)[0];
    }

    /// <summary>The active goals; or, given a goal, that goal and the goals it includes.</summary>
    private IReadOnlyList<(GoalList List, Goal Entry)> GetGoalsToCount(GoalId? only)
    {
        if (only is null) return GetActiveGoals().ToList();
        var goal = Lists.SelectMany(l => l.Entries.Select(e => (List: l, Entry: e)))
            .Where(g => new GoalId(g.List.File, g.Entry.Title) == only).Take(1).ToList();
        var included = goal.SelectMany(g => GetCountedIncludes(GetNode(g.List, g.Entry)))
            .Where(n => n.Entry is not null).Select(n => (n.List!, n.Entry!));
        return goal.Concat(included).ToList();
    }

    private List<ItemShortfall> CombineIntoOpenNeeds(IEnumerable<Wanted> wanted, bool nice) => wanted
        .GroupBy(w => w.Need.Item).Select(group =>
        {
            var usedUp = group.Any(w => w.Need.Consumed);
            var total = usedUp ? SumCapped(group.Select(w => w.Amount)) : group.Max(w => w.Amount);
            var written = group.SelectMany(w => w.Entry.Needs.Where(n => GetNeedRef(w.Entry, n) == group.Key)).ToList();
            var counted = total > 1 || written.Any(n => n.Amount is not null);
            var links = written.SelectMany(n => n.Links).DistinctBy(l => l.Url).ToList();
            var goalTitles = group.Select(w => w.Entry.Title).Distinct().ToList();
            return new ItemShortfall(group.Key, GetAmountHeld(group.Key), total, counted, usedUp, links, goalTitles)
            {
                Optional = nice,
                ForFinished = group.Where(w => w.Finished).Select(w => (w.List, w.Entry.Title, w.Amount)).ToList(),
            };
        }).ToList();

    // ---- one goal including another ----

    /// <summary>The node for a goal. A card id that isn't among the game's cards is left out.</summary>
    public GoalNode GetNode(GoalList list, Goal entry)
    {
        var card = entry.Card is { } id && cards.ContainsKey(id) ? id : null;
        return new GoalNode(card, list, entry);
    }

    /// <summary>The node for a card, with the goal connected to it in this playthrough if there is one.</summary>
    public GoalNode GetCardNode(string id) =>
        goalByCard.TryGetValue(id, out var goal) ? new GoalNode(id, goal.List, goal.Entry) : new GoalNode(id);

    public (GoalList List, Goal Entry)? FindGoalOfCard(string? card) =>
        card is not null && goalByCard.TryGetValue(card, out var goal) ? goal : null;

    /// <summary>What a node includes directly, not what those include in turn.</summary>
    public IReadOnlyList<GoalNode> GetDirectIncludes(GoalNode node)
    {
        var byCard = node.Card is { } id && cards.TryGetValue(id, out var ids)
            ? ids.Where(cards.ContainsKey).Select(GetCardNode)
            : [];
        var byTitle = node.Entry?.Includes
            .Select(title => node.List!.Entries.FirstOrDefault(e => Names.Same(e.Title, title)))
            .OfType<Goal>()
            .Select(e => GetNode(node.List!, e)) ?? [];
        return byCard.Concat(byTitle).Where(n => n != node).Distinct().ToList();
    }

    /// <summary>Everything a node includes, at any depth. A loop written by hand stops where it started.</summary>
    public IReadOnlyList<GoalNode> GetAllIncludes(GoalNode node) => CollectIncludes(node, _ => true);

    /// <summary>What counts toward a node's totals. A goal in Later counts everything it includes; any other goal skips included goals in Later.</summary>
    private IReadOnlyList<GoalNode> GetCountedIncludes(GoalNode node)
    {
        var countAll = node.Entry is null || GetPlace(node.List!, node.Entry) == GoalPlace.Later;
        return CollectIncludes(node, n => countAll || n.Entry is null || GetPlace(n.List!, n.Entry) != GoalPlace.Later);
    }

    /// <summary>Walks everything a node includes, at any depth, going only into nodes <paramref name="follow"/> accepts.</summary>
    private List<GoalNode> CollectIncludes(GoalNode from, Func<GoalNode, bool> follow)
    {
        var seen = new HashSet<GoalNode> { from };
        var found = new List<GoalNode>();

        void Visit(GoalNode node)
        {
            foreach (var included in GetDirectIncludes(node))
            {
                if (!follow(included) || !seen.Add(included)) continue;
                found.Add(included);
                Visit(included);
            }
        }

        Visit(from);
        return found;
    }

    /// <summary>The nodes that include this one directly.</summary>
    public IReadOnlyList<GoalNode> GetIncludedBy(GoalNode node)
    {
        var everyNode = Lists.SelectMany(l => l.Entries.Select(e => GetNode(l, e)))
            .Concat(cards.Keys.Select(GetCardNode)).Distinct();
        return everyNode.Where(n => GetDirectIncludes(n).Contains(node)).ToList();
    }

    /// <summary>Whether one node can include another: not itself, and not something that already includes it.</summary>
    public bool CanInclude(GoalNode bigger, GoalNode smaller) =>
        bigger != smaller && !GetAllIncludes(smaller).Contains(bigger);

    // ---- what doesn't add up ----

    /// <summary>Names that some entries keep and others use up. They count as used up until the user settles it.</summary>
    public IReadOnlyList<string> FindNeedKindConflicts() =>
        GetSharedNeeds().Where(n => !n.Consumed && usedUpNames.Contains(Names.Key(n.Name))).Select(n => n.Name)
            .DistinctBy(Names.Key).ToList();

    /// <summary>Cards that more than one goal names. Only the first of those goals counts as connected to the card.</summary>
    public IReadOnlyList<(string Card, IReadOnlyList<(GoalList List, Goal Entry)> Goals)> FindSharedCards() =>
        Lists.SelectMany(l => l.Entries.Select(e => (List: l, Entry: e)))
            .Where(goal => goal.Entry.Card is not null)
            .GroupBy(goal => goal.Entry.Card!, StringComparer.OrdinalIgnoreCase)
            .Where(group => group.Count() > 1)
            .Select(group => (group.Key, (IReadOnlyList<(GoalList, Goal)>)group.ToList()))
            .ToList();

    /// <summary>Things held that nothing in this playthrough needs, perhaps because they were renamed outside Sidecar.</summary>
    public IReadOnlyList<ItemKey> FindUnneededHeld()
    {
        // A list that couldn't be read may need them.
        if (Lists.Any(l => !l.Readable)) return [];
        var needed = Lists.SelectMany(l => l.Entries).SelectMany(e => e.Needs.Select(n => GetNeedRef(e, n)))
            .ToHashSet();
        return State.Held.Where(n => !needed.Contains(n)).ToList();
    }

    /// <summary>Progress records for lists that are gone. A record that only says "working" holds nothing worth keeping, so it's left out.</summary>
    public IReadOnlyList<GoalProgress> FindOrphanedProgress() =>
        State.Entries.Where(p =>
            !p.IsPlain && !Lists.Any(l => string.Equals(l.File, p.List, StringComparison.OrdinalIgnoreCase))).ToList();

    /// <summary>Progress records for goals that are no longer in a list, perhaps because they were renamed outside Sidecar.</summary>
    public IReadOnlyList<GoalProgress> FindLeftoverProgress(GoalList list)
    {
        if (!list.Readable) return [];
        return State.Entries.Where(p => !p.IsPlain
                                        && string.Equals(p.List, list.File, StringComparison.OrdinalIgnoreCase)
                                        && !list.Entries.Any(e => Names.Same(e.Title, p.Title))).ToList();
    }
}