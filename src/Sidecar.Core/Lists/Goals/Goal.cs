using Sidecar.Core.Lists.Needs;
using Sidecar.Core.Lists.Tracking;

namespace Sidecar.Core.Lists.Goals;

/// <summary>
/// A goal in a playthrough: what its list file says, joined with its progress record, its reference card and the
/// goals it includes. Questions about a goal are asked of it.
/// </summary>
public sealed class Goal
{
    private readonly Lazy<IReadOnlyList<Goal>> includes;
    private readonly Lazy<IReadOnlyList<GoalRequirement>> requirements;

    internal Goal(GoalDefinition definition, GoalList list)
    {
        Definition = definition;
        List = list;
        Id = new GoalId(list.Definition.File, definition.Title);
        Progress = Playthrough.FindProgress(Id);
        Card = Playthrough.FindCard(definition.Card);
        includes = new(FindIncludes);
        requirements = new(CombineRequirements);
    }

    public GoalDefinition Definition { get; }
    public GoalList List { get; }
    public GoalId Id { get; }

    /// <summary>Its progress record, or null when it has none.</summary>
    public GoalProgress? Progress { get; }

    /// <summary>The reference card it names, when the game has that card.</summary>
    public ReferenceCard? Card { get; }

    /// <summary>A goal with no progress record counts as being worked on.</summary>
    public GoalPlace Place => Progress?.Place ?? GoalPlace.Working;

    public bool IsFinished => Place == GoalPlace.Finished;

    /// <summary>
    /// The goals it includes directly: those connected to the cards its card includes, then those it names by title
    /// in its own list.
    /// </summary>
    public IReadOnlyList<Goal> Includes => includes.Value;

    /// <summary>The goals that include this one directly.</summary>
    public IReadOnlyList<Goal> IncludedBy =>
        Playthrough.Goals.Where(other => other.Includes.Any(included => included.Id == Id))
            .DistinctBy(other => other.Id).ToList();

    /// <summary>
    /// What it requires, one row per item. When it lists an item as both required and optional, it's required.
    /// </summary>
    public IReadOnlyList<GoalRequirement> Requirements => requirements.Value;

    /// <summary>The rows it can't be finished without.</summary>
    public IReadOnlyList<GoalRequirement> RequiredItems =>
        Requirements.Where(requirement => !requirement.Optional).ToList();

    private Playthrough Playthrough => List.Playthrough;

    /// <summary>Every goal it includes, at any depth.</summary>
    public IReadOnlyList<Goal> GetAllIncludes() => IncludeWalk.From(this, _ => true).Goals;

    /// <summary>
    /// What counts toward its totals. A goal in Later counts everything it includes; any other goal skips included
    /// goals that are in Later.
    /// </summary>
    public IReadOnlyList<Goal> GetCountedIncludes()
    {
        var countAll = Place == GoalPlace.Later;
        return IncludeWalk.From(this, included => countAll || included.Place != GoalPlace.Later).Goals;
    }

    /// <summary>Whether it can include another goal: not itself, and not one that already includes it.</summary>
    public bool CanInclude(Goal smaller) => smaller.Id != Id && smaller.GetAllIncludes().All(goal => goal.Id != Id);

    /// <summary>Whether it can include a card: not one that already includes it.</summary>
    public bool CanInclude(ReferenceCard smaller)
    {
        if (smaller.Goal is { } smallerGoal) return CanInclude(smallerGoal);
        return IncludeWalk.From(smaller, _ => true).Goals.All(goal => goal.Id != Id);
    }

    /// <summary>
    /// The goals it includes that have to be finished first. A goal in Later doesn't block it, and neither does a goal
    /// that includes this one in turn.
    /// </summary>
    public IReadOnlyList<Goal> FindBlockingGoals()
    {
        var blocking = new List<Goal>();
        foreach (var included in GetCountedIncludes())
        {
            if (included.IsFinished) continue;
            var includesThisGoal = included.GetCountedIncludes().Any(other => other.Id == Id);
            if (!includesThisGoal) blocking.Add(included);
        }

        return blocking;
    }

    /// <summary>Whether everything it requires is held and nothing it includes blocks it. True when it requires and includes nothing.</summary>
    public bool CanFinish() =>
        RequiredItems.All(requirement => Playthrough.GetAmountHeld(requirement.Item) >= requirement.Count) &&
        FindBlockingGoals().Count == 0;

    /// <summary>Whether it can be finished and has something to finish: a requirement, or a goal it includes.</summary>
    public bool IsReady()
    {
        if (!CanFinish()) return false;
        if (RequiredItems.Count > 0) return true;
        return GetCountedIncludes().Count > 0;
    }

    /// <summary>Whether it has enough of an item. A finished goal keeps what it required, whatever is held now.</summary>
    public bool IsMet(GoalRequirement requirement)
    {
        if (!IsFinished) return Playthrough.GetAmountHeld(requirement.Item) >= requirement.Count;
        return !requirement.Optional || GetRemainingOptionalAmount(requirement) == 0;
    }

    /// <summary>
    /// How far along it is, from 0 to 1, counting what the goals it includes require too. It's the average over the
    /// items, so having 7 of 8 of something counts as 7/8. Null when nothing is required.
    /// </summary>
    public double? GetCompletion()
    {
        var totals = GetTotals();
        if (totals.Count == 0) return null;
        return totals.Average(total => total.Total == 0 ? 1 : (double)total.Have / total.Total);
    }

    /// <summary>
    /// What it and everything it counts require, one row per item. What finished goals needed counts as had.
    /// </summary>
    public IReadOnlyList<RequirementTotal> GetTotals() => Playthrough.SumTotals(GetCountedIncludes().Prepend(this));

    /// <summary>What it and the goals it counts still need, one row per item.</summary>
    public IReadOnlyList<ItemShortfall> GetShortfalls() =>
        Playthrough.CombineRequired(GetCountedIncludes().Prepend(this));

    /// <summary>
    /// What's optional for it and the goals it counts, and for finished ones until they have it. Anything an active
    /// goal requires is left to <see cref="GetShortfalls"/>.
    /// </summary>
    public IReadOnlyList<ItemShortfall> GetOptionalShortfalls() =>
        Playthrough.CombineOptional(GetCountedIncludes().Prepend(this));

    /// <summary>How much of an optional item it still wants once finished, or null when it wants no more.</summary>
    public ItemShortfall? FindRemainingOptional(ItemKey item)
    {
        if (!IsFinished) return null;
        var requirement = Requirements.FirstOrDefault(candidate => candidate.Item == item && candidate.Optional);
        if (requirement is null) return null;
        return Playthrough.DescribeRemainingOptional(this, requirement);
    }

    /// <summary>How much more of an optional item a finished goal wants: what it hasn't spent, or doesn't hold yet.</summary>
    internal int GetRemainingOptionalAmount(GoalRequirement requirement)
    {
        if (!requirement.Consumed)
            return Playthrough.GetAmountHeld(requirement.Item) >= requirement.Count ? 0 : requirement.Count;
        var spentOnThisGoal = Progress?.Spent
            .Where(spent => Names.Same(spent.Name, requirement.Name))
            .Select(spent => spent.Amount) ?? [];
        return Math.Max(0, requirement.Count - Amounts.SumCapped(spentOnThisGoal));
    }

    private IReadOnlyList<Goal> FindIncludes()
    {
        var byCard = Card?.IncludesAsWritten.Select(card => card.Goal).OfType<Goal>() ?? [];
        var byTitle = Definition.Includes.Select(List.FindGoal).OfType<Goal>();
        return byCard.Concat(byTitle).Where(goal => goal.Id != Id).DistinctBy(goal => goal.Id).ToList();
    }

    private IReadOnlyList<GoalRequirement> CombineRequirements() =>
        Definition.Needs.GroupBy(Definition.GetItemKey).Select(group =>
        {
            var optional = group.All(requirement => requirement.Optional);
            var amounts = group.Where(requirement => requirement.Optional == optional)
                .Select(requirement => requirement.Count);
            var consumed = group.Key.IsPart
                ? group.Any(requirement => requirement.Consumed)
                : Playthrough.IsConsumedName(group.Key.Name);
            return new GoalRequirement(group.Key, Amounts.Combine(amounts, consumed), consumed, optional);
        }).ToList();
}