namespace Sidecar.Core.Lists;

/// <summary>
/// What goals require, what's held, and what's still missing. An item is either consumed, so each goal spends its
/// own, or kept, so holding it once covers every goal.
/// </summary>
public sealed class RequirementMath
{
    private readonly IReadOnlyList<GoalListDefinition> lists;
    private readonly Progress progress;
    private readonly GoalStatus status;
    private readonly IncludeGraph includes;
    private readonly HashSet<string> consumedNames = [];

    public RequirementMath(IReadOnlyList<GoalListDefinition> lists, Progress progress, GoalStatus status, IncludeGraph includes)
    {
        this.lists = lists;
        this.progress = progress;
        this.status = status;
        this.includes = includes;
        // A name means the same item everywhere in the game. If any goal consumes it, it counts as consumed for all of them.
        foreach (var requirement in GetSharedRequirements().Where(r => r.Consumed))
            consumedNames.Add(Names.Key(requirement.Name));
    }

    public int GetAmountHeld(ItemKey item) => progress.Of(item);

    /// <summary>Whether items by this name are consumed: true or false when some goal requires it, null when none does.</summary>
    public bool? IsConsumed(string name)
    {
        if (IsConsumedName(name)) return true;
        if (GetSharedRequirements().Any(r => Names.Same(r.Name, name))) return false;
        return null;
    }

    /// <summary>Whether one requirement's item is consumed. A goal-specific requirement decides that for itself.</summary>
    public bool IsConsumed(Requirement requirement) =>
        requirement.GoalSpecific ? requirement.Consumed : IsConsumedName(requirement.Name);

    /// <summary>
    /// What one goal requires, one row per item. When the goal lists an item as both required and optional, it's
    /// required.
    /// </summary>
    public IReadOnlyList<GoalRequirement> GetGoalRequirements(GoalDefinition goal) =>
        goal.Needs.GroupBy(goal.GetItemKey).Select(group =>
        {
            var optional = group.All(r => r.Optional);
            var amounts = group.Where(r => r.Optional == optional).Select(r => r.Count);
            var consumed = group.Key.IsPart ? group.Any(r => r.Consumed) : consumedNames.Contains(group.Key.Key);
            return new GoalRequirement(group.Key, CombineAmounts(amounts, consumed), consumed, optional);
        }).ToList();

    public IReadOnlyList<GoalRequirement> GetRequired(GoalDefinition goal) =>
        GetGoalRequirements(goal).Where(r => !r.Optional).ToList();

    /// <summary>
    /// The goals this one includes that have to be finished first. A goal in Later doesn't block it, and neither does
    /// a goal that includes this one in turn.
    /// </summary>
    public IReadOnlyList<GoalNode> FindBlockingGoals(GoalDefinition goal)
    {
        if (lists.FindListOf(goal) is not { } list) return [];
        var blocking = new List<GoalNode>();
        foreach (var included in includes.GetCountedIncludes(includes.GetNode(list, goal)))
        {
            if (included.Entry is null || status.IsFinished(included.List!, included.Entry)) continue;
            var includesThisGoal = includes.GetCountedIncludes(includes.GetNode(included.List!, included.Entry))
                .Any(other => other.List?.File == list.File && Names.Same(other.Entry!.Title, goal.Title));
            if (!includesThisGoal) blocking.Add(included);
        }

        return blocking;
    }

    /// <summary>Whether everything it requires is held and nothing it includes blocks it. True when it requires and includes nothing.</summary>
    public bool CanFinish(GoalDefinition goal) =>
        GetRequired(goal).All(r => GetAmountHeld(r.Item) >= r.Count) && FindBlockingGoals(goal).Count == 0;

    /// <summary>Whether it can be finished and has something to finish: a requirement, or a goal it includes.</summary>
    public bool IsReady(GoalDefinition goal)
    {
        if (!CanFinish(goal)) return false;
        if (GetRequired(goal).Count > 0) return true;
        return lists.FindListOf(goal) is { } list &&
               includes.GetCountedIncludes(includes.GetNode(list, goal)).Any(n => n.Entry is not null);
    }

    /// <summary>Whether a goal has enough of an item. A finished goal keeps what it required, whatever is held now.</summary>
    public bool IsMet(GoalListDefinition list, GoalDefinition goal, GoalRequirement requirement)
    {
        if (!status.IsFinished(list, goal)) return GetAmountHeld(requirement.Item) >= requirement.Count;
        return !requirement.Optional || GetRemainingOptionalAmount(list, goal, requirement) == 0;
    }

    /// <summary>
    /// How far along a goal is, from 0 to 1, counting what the goals it includes require too. It's the average over
    /// the items, so having 7 of 8 of something counts as 7/8. Null when nothing is required.
    /// </summary>
    public double? GetCompletion(GoalDefinition goal)
    {
        if (lists.FindListOf(goal) is not { } list) return null;
        var totals = GetTotals(includes.GetNode(list, goal));
        if (totals.Count == 0) return null;
        return totals.Average(t => t.Total == 0 ? 1 : (double)t.Have / t.Total);
    }

    /// <summary>
    /// What a goal and everything it includes require, one row per item. Goals in Later are left out, unless the goal
    /// itself is in Later. What finished goals needed counts as had.
    /// </summary>
    public IReadOnlyList<RequirementTotal> GetTotals(GoalNode node)
    {
        var goals = includes.GetCountedIncludes(node).Prepend(node).Where(n => n.Entry is not null);
        var required = goals.SelectMany(n =>
            GetRequired(n.Entry!).Select(requirement =>
                (Requirement: requirement, Finished: status.IsFinished(n.List!, n.Entry!))));
        return required.GroupBy(r => r.Requirement.Item).Select(group =>
        {
            var consumed = group.First().Requirement.Consumed;
            var total = CombineAmounts(group.Select(r => r.Requirement.Count), consumed);
            var finishedAmounts = group.Where(r => r.Finished).Select(r => r.Requirement.Count);
            var held = GetAmountHeld(group.Key);
            // A consumed item was spent by the finished goals; a kept one is still held from when they finished.
            var have = consumed
                ? (int)Math.Min(total, (long)SumCapped(finishedAmounts) + held)
                : Math.Min(Math.Max(held, finishedAmounts.DefaultIfEmpty(0).Max()), total);
            return new RequirementTotal(group.Key, have, total);
        }).ToList();
    }

    /// <summary>
    /// What the active goals still need, one row per item; or, given a goal, what it and the goals it includes need.
    /// </summary>
    public IReadOnlyList<ItemShortfall> GetShortfalls(GoalId? only = null)
    {
        var demands = GetGoalsToCount(only)
            .Where(goal => !status.IsFinished(goal.List, goal.Entry))
            .SelectMany(goal =>
                GetRequired(goal.Entry).Select(r => new Demand(goal.List, goal.Entry, r, r.Count, Finished: false)));
        return CombineIntoShortfalls(demands, optional: false);
    }

    /// <summary>
    /// What's optional for the same goals, and for finished goals until they have it. Anything an active goal requires
    /// is left to <see cref="GetShortfalls"/>.
    /// </summary>
    public IReadOnlyList<ItemShortfall> GetOptionalShortfalls(GoalId? only = null)
    {
        var required = status.GetActiveGoals().SelectMany(goal => GetRequired(goal.Entry)).Select(r => r.Item)
            .ToHashSet();
        var goals = only is null ? status.GetActiveGoals().Concat(status.GetFinishedGoals()) : GetGoalsToCount(only);
        var demands = goals
            .SelectMany(goal => GetGoalRequirements(goal.Entry)
                .Where(r => r.Optional && !required.Contains(r.Item))
                .Select(r => DemandOptional(goal.List, goal.Entry, r)))
            .Where(demand => demand.Amount > 0);
        // A row only for finished goals has nothing left to say once the item is held.
        return CombineIntoShortfalls(demands, optional: true)
            .Where(shortfall => !shortfall.Met || shortfall.For.Count > shortfall.ForFinished.Count)
            .ToList();
    }

    /// <summary>How much of an optional item a finished goal still wants, or null when it wants no more.</summary>
    public ItemShortfall? FindRemainingOptional(GoalListDefinition list, GoalDefinition goal, ItemKey item)
    {
        if (!status.IsFinished(list, goal)) return null;
        if (GetGoalRequirements(goal).FirstOrDefault(r => r.Item == item && r.Optional) is not
            { } requirement) return null;
        var demand = DemandOptional(list, goal, requirement);
        if (demand.Amount <= 0) return null;
        return CombineIntoShortfalls([demand], optional: true)[0];
    }

    /// <summary>Every requirement that isn't goal-specific. A goal-specific one doesn't affect other goals.</summary>
    internal IEnumerable<Requirement> GetSharedRequirements() =>
        lists.SelectMany(list => list.Entries).SelectMany(goal => goal.Needs).Where(r => !r.GoalSpecific);

    internal bool IsConsumedName(string name) => consumedNames.Contains(Names.Key(name));

    /// <summary>One goal's demand for one item, before demands are combined into a row per item.</summary>
    private sealed record Demand(GoalListDefinition List, GoalDefinition Goal, GoalRequirement Requirement, int Amount, bool Finished);

    /// <summary>A finished goal only still wants what it hasn't spent or doesn't hold yet.</summary>
    private Demand DemandOptional(GoalListDefinition list, GoalDefinition goal, GoalRequirement requirement) =>
        status.IsFinished(list, goal)
            ? new Demand(list, goal, requirement, GetRemainingOptionalAmount(list, goal, requirement), Finished: true)
            : new Demand(list, goal, requirement, requirement.Count, Finished: false);

    private int GetRemainingOptionalAmount(GoalListDefinition list, GoalDefinition goal, GoalRequirement requirement)
    {
        if (!requirement.Consumed) return GetAmountHeld(requirement.Item) >= requirement.Count ? 0 : requirement.Count;
        var spentOnThisGoal = status.FindProgress(list, goal)?.Spent.Where(s => Names.Same(s.Name, requirement.Name))
            .Select(s => s.Amount) ?? [];
        return Math.Max(0, requirement.Count - SumCapped(spentOnThisGoal));
    }

    /// <summary>The active goals; or, given a goal, that goal and the goals it includes.</summary>
    private IReadOnlyList<(GoalListDefinition List, GoalDefinition Entry)> GetGoalsToCount(GoalId? only)
    {
        if (only is null) return status.GetActiveGoals().ToList();
        var goal = lists.AllGoals().Where(g => new GoalId(g.List.File, g.Entry.Title) == only).Take(1).ToList();
        var included = goal
            .SelectMany(g => includes.GetCountedIncludes(includes.GetNode(g.List, g.Entry)))
            .Where(n => n.Entry is not null)
            .Select(n => (n.List!, n.Entry!));
        return goal.Concat(included).ToList();
    }

    private List<ItemShortfall> CombineIntoShortfalls(IEnumerable<Demand> demands, bool optional) =>
        demands.GroupBy(d => d.Requirement.Item).Select(group =>
        {
            var consumed = group.Any(d => d.Requirement.Consumed);
            var total = CombineAmounts(group.Select(d => d.Amount), consumed);
            var written = group.SelectMany(d => d.Goal.Needs.Where(r => d.Goal.GetItemKey(r) == group.Key)).ToList();
            var showAsCount = total > 1 || written.Any(r => r.Amount is not null);
            var links = written.SelectMany(r => r.Links).DistinctBy(link => link.Url).ToList();
            var goalTitles = group.Select(d => d.Goal.Title).Distinct().ToList();
            return new ItemShortfall(group.Key, GetAmountHeld(group.Key), total, showAsCount, consumed, links,
                goalTitles)
            {
                Optional = optional,
                ForFinished = group.Where(d => d.Finished).Select(d => (d.List, d.Goal.Title, d.Amount)).ToList(),
            };
        }).ToList();

    /// <summary>The one rule for adding up demands for an item: consumed amounts add up; for a kept item, the largest is enough.</summary>
    private static int CombineAmounts(IEnumerable<int> amounts, bool consumed) =>
        consumed ? SumCapped(amounts) : amounts.Max();

    /// <summary>Adds the amounts, capping the result at int.MaxValue instead of overflowing.</summary>
    private static int SumCapped(IEnumerable<int> amounts) => (int)Math.Min(int.MaxValue, amounts.Sum(n => (long)n));
}