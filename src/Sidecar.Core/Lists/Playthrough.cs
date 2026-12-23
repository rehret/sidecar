using Sidecar.Core.Lists.Goals;
using Sidecar.Core.Lists.Needs;
using Sidecar.Core.Lists.Tracking;
using Sidecar.Core.Reference;

namespace Sidecar.Core.Lists;

/// <summary>
/// A playthrough's lists, goals and reference cards, joined once from their files with its progress. It never changes
/// anything; changes go through ListEditor and CardEditor, and the files are read again.
/// </summary>
public sealed class Playthrough
{
    private readonly Dictionary<GoalId, GoalProgress> progressById = [];
    private readonly Dictionary<string, ReferenceCard> cardsById = new(StringComparer.OrdinalIgnoreCase);
    private readonly HashSet<string> consumedNames = [];

    /// <param name="cards">The game's reference items. Only those with an id can be included or connected to a goal.</param>
    public Playthrough(IReadOnlyList<GoalListDefinition> lists,
        Progress progress,
        IEnumerable<ReferenceItem>? cards = null)
    {
        Progress = progress;
        foreach (var record in progress.Entries) progressById[new GoalId(record.List, record.Title)] = record;
        foreach (var item in cards ?? [])
        {
            if (item.Id is { } id) cardsById.TryAdd(id, new ReferenceCard(item, id, this));
        }

        // A name means the same item everywhere in the game. If any goal consumes it, it counts as consumed for all of them.
        var sharedRequirements = lists.SelectMany(list => list.Goals).SelectMany(goal => goal.Needs)
            .Where(r => !r.GoalSpecific);
        foreach (var requirement in sharedRequirements.Where(r => r.Consumed))
            consumedNames.Add(Names.Key(requirement.Name));

        Lists = lists.Select(list => new GoalList(list, this)).ToList();
        Goals = Lists.SelectMany(list => list.Goals).ToList();
    }

    public IReadOnlyList<GoalList> Lists { get; }
    public Progress Progress { get; }

    /// <summary>Every goal in every list, in list order.</summary>
    public IReadOnlyList<Goal> Goals { get; }

    public IReadOnlyCollection<ReferenceCard> Cards => cardsById.Values;

    public IEnumerable<Goal> UnfinishedGoals => Goals.Where(goal => !goal.IsFinished);
    public IEnumerable<Goal> FinishedGoals => Goals.Where(goal => goal.IsFinished);

    /// <summary>Every goal that isn't finished or in Later.</summary>
    public IEnumerable<Goal> ActiveGoals => Goals.Where(goal => goal.Place == GoalPlace.Working);

    /// <summary>Nothing is being worked on, but some goals are left for later.</summary>
    public bool IsIdle() => !ActiveGoals.Any() && UnfinishedGoals.Any();

    /// <summary>What couldn't be read in the progress file and the lists, a line each. Null when everything could.</summary>
    public string? DescribeProblems() =>
        string.Join("\n", Progress.Problems.Concat(Lists.Select(l => l.Definition).Where(l => !l.Readable).SelectMany(l => l.Problems))) is { Length: > 0 } text ? text : null;

    public ReferenceCard? FindCard(string? id) =>
        id is not null && cardsById.TryGetValue(id, out var card) ? card : null;

    public Goal? FindGoal(GoalId id) => Goals.FirstOrDefault(goal => goal.Id == id);

    public int GetAmountHeld(ItemKey item) => Progress.Of(item);

    /// <summary>Whether items by this name are consumed: true or false when some goal requires it, null when none does.</summary>
    public bool? IsConsumed(string name)
    {
        if (IsConsumedName(name)) return true;
        if (GetSharedRequirements().Any(requirement => Names.Same(requirement.Name, name))) return false;
        return null;
    }

    /// <summary>Whether one requirement's item is consumed. A goal-specific requirement decides that for itself.</summary>
    public bool IsConsumed(Requirement requirement) =>
        requirement.GoalSpecific ? requirement.Consumed : IsConsumedName(requirement.Name);

    /// <summary>What the active goals still need, one row per item.</summary>
    public IReadOnlyList<ItemShortfall> GetShortfalls() => CombineRequired(ActiveGoals);

    /// <summary>
    /// What's optional for the active goals, and for finished goals until they have it. Anything an active goal
    /// requires is left to <see cref="GetShortfalls"/>.
    /// </summary>
    public IReadOnlyList<ItemShortfall> GetOptionalShortfalls() => CombineOptional(ActiveGoals.Concat(FinishedGoals));

    /// <summary>Every requirement that isn't goal-specific. A goal-specific one doesn't affect other goals.</summary>
    internal IEnumerable<Requirement> GetSharedRequirements() =>
        Goals.SelectMany(goal => goal.Definition.Needs).Where(requirement => !requirement.GoalSpecific);

    internal bool IsConsumedName(string name) => consumedNames.Contains(Names.Key(name));

    internal GoalProgress? FindProgress(GoalId id) => progressById.GetValueOrDefault(id);

    /// <summary>What these goals require, one row per item. What finished goals needed counts as had.</summary>
    internal IReadOnlyList<RequirementTotal> SumTotals(IEnumerable<Goal> goals)
    {
        var required = goals.SelectMany(goal =>
            goal.RequiredItems.Select(requirement => (Requirement: requirement, Finished: goal.IsFinished)));
        return required.GroupBy(row => row.Requirement.Item).Select(group =>
        {
            var consumed = group.First().Requirement.Consumed;
            var total = Amounts.Combine(group.Select(row => row.Requirement.Count), consumed);
            var finishedAmounts = group.Where(row => row.Finished).Select(row => row.Requirement.Count);
            var held = GetAmountHeld(group.Key);
            // A consumed item was spent by the finished goals; a kept one is still held from when they finished.
            var have = consumed
                ? (int)Math.Min(total, (long)Amounts.SumCapped(finishedAmounts) + held)
                : Math.Min(Math.Max(held, finishedAmounts.DefaultIfEmpty(0).Max()), total);
            return new RequirementTotal(group.Key, have, total);
        }).ToList();
    }

    /// <summary>What the unfinished ones among these goals still require, one row per item.</summary>
    internal IReadOnlyList<ItemShortfall> CombineRequired(IEnumerable<Goal> goals)
    {
        var demands = goals
            .Where(goal => !goal.IsFinished)
            .SelectMany(goal => goal.RequiredItems.Select(requirement =>
                new Demand(goal, requirement, requirement.Count, Finished: false)));
        return CombineIntoShortfalls(demands, optional: false);
    }

    /// <summary>What's optional for these goals and not required by any active goal, one row per item.</summary>
    internal IReadOnlyList<ItemShortfall> CombineOptional(IEnumerable<Goal> goals)
    {
        var requiredByActive = ActiveGoals.SelectMany(goal => goal.RequiredItems)
            .Select(requirement => requirement.Item).ToHashSet();
        var demands = goals
            .SelectMany(goal => goal.Requirements
                .Where(requirement => requirement.Optional && !requiredByActive.Contains(requirement.Item))
                .Select(requirement => DemandOptional(goal, requirement)))
            .Where(demand => demand.Amount > 0);
        // A row only for finished goals has nothing left to say once the item is held.
        return CombineIntoShortfalls(demands, optional: true)
            .Where(shortfall => !shortfall.Met || shortfall.For.Count > shortfall.ForFinished.Count)
            .ToList();
    }

    /// <summary>The row for what one finished goal still wants of an optional item, or null when it wants no more.</summary>
    internal ItemShortfall? DescribeRemainingOptional(Goal goal, GoalRequirement requirement)
    {
        var demand = DemandOptional(goal, requirement);
        if (demand.Amount <= 0) return null;
        return CombineIntoShortfalls([demand], optional: true)[0];
    }

    /// <summary>One goal's demand for one item, before demands are combined into a row per item.</summary>
    private sealed record Demand(Goal Goal, GoalRequirement Requirement, int Amount, bool Finished);

    /// <summary>A finished goal only still wants what it hasn't spent or doesn't hold yet.</summary>
    private static Demand DemandOptional(Goal goal, GoalRequirement requirement) =>
        goal.IsFinished
            ? new Demand(goal, requirement, goal.GetRemainingOptionalAmount(requirement), Finished: true)
            : new Demand(goal, requirement, requirement.Count, Finished: false);

    private List<ItemShortfall> CombineIntoShortfalls(IEnumerable<Demand> demands, bool optional) =>
        demands.GroupBy(demand => demand.Requirement.Item).Select(group =>
        {
            var consumed = group.Any(demand => demand.Requirement.Consumed);
            var total = Amounts.Combine(group.Select(demand => demand.Amount), consumed);
            var written = group
                .SelectMany(demand =>
                    demand.Goal.Definition.Needs.Where(r => demand.Goal.Definition.GetItemKey(r) == group.Key))
                .ToList();
            var showAsCount = total > 1 || written.Any(requirement => requirement.Amount is not null);
            var links = written.SelectMany(requirement => requirement.Links).DistinctBy(link => link.Url).ToList();
            var goalTitles = group.Select(demand => demand.Goal.Definition.Title).Distinct().ToList();
            return new ItemShortfall(group.Key, GetAmountHeld(group.Key), total, showAsCount, consumed, links,
                goalTitles)
            {
                Optional = optional,
                ForFinished = group
                    .Where(demand => demand.Finished)
                    .Select(demand => (demand.Goal.List.Definition, demand.Goal.Definition.Title, demand.Amount))
                    .ToList(),
            };
        }).ToList();
}