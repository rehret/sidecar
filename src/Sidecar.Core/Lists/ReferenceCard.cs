using Sidecar.Core.Lists.Goals;
using Sidecar.Core.Lists.Needs;
using Sidecar.Core.Reference;

namespace Sidecar.Core.Lists;

/// <summary>A reference card in a playthrough: the item from the reference files, the cards it includes, and the goal connected to it.</summary>
public sealed class ReferenceCard
{
    private readonly Playthrough playthrough;
    private readonly Lazy<IReadOnlyList<ReferenceCard>> includes;
    private readonly Lazy<Goal?> goal;

    internal ReferenceCard(ReferenceItem item, string id, Playthrough playthrough)
    {
        Item = item;
        Id = id;
        this.playthrough = playthrough;
        includes = new(FindIncludes);
        goal = new(FindGoal);
    }

    public ReferenceItem Item { get; }
    public string Id { get; }
    public string Name => Item.Name;

    /// <summary>The goal connected to it: the first goal in the playthrough that names it.</summary>
    public Goal? Goal => goal.Value;

    /// <summary>The cards it includes directly. Ids that aren't among the game's cards are left out.</summary>
    public IReadOnlyList<ReferenceCard> Includes => includes.Value.Where(card => card != this).ToList();

    /// <summary>
    /// The same, keeping this card when it names itself: a second goal naming it still includes the goal connected to it.
    /// </summary>
    internal IReadOnlyList<ReferenceCard> IncludesAsWritten => includes.Value;

    /// <summary>The cards that include this one directly.</summary>
    public IReadOnlyList<ReferenceCard> IncludedBy =>
        playthrough.Cards.Where(other => other.Includes.Contains(this)).ToList();

    /// <summary>Every goal it includes, at any depth: its own goal's, or those reached through the cards it includes.</summary>
    public IReadOnlyList<Goal> GetIncludedGoals() => IncludeWalk.From(this, _ => true).Goals;

    /// <summary>
    /// What the goals it reaches require, one row per item. With a goal, that's the goal's totals; without one, every
    /// goal it reaches counts, even those in Later.
    /// </summary>
    public IReadOnlyList<RequirementTotal> GetTotals() =>
        Goal is { } connected ? connected.GetTotals() : playthrough.SumTotals(IncludeWalk.From(this, _ => true).Goals);

    /// <summary>Whether this card can include another: not itself, and not something that already includes it.</summary>
    public bool CanInclude(ReferenceCard smaller)
    {
        if (Goal is { } connected) return connected.CanInclude(smaller);
        if (smaller.Goal is { } smallerGoal) return CanInclude(smallerGoal);
        return smaller != this && !IncludeWalk.From(smaller, _ => true).Cards.Contains(this);
    }

    /// <summary>Whether this card can include a goal: not one that already includes it.</summary>
    public bool CanInclude(Goal smaller)
    {
        if (Goal is { } connected) return connected.CanInclude(smaller);
        return !IncludeWalk.From(smaller, _ => true).Cards.Contains(this);
    }

    private IReadOnlyList<ReferenceCard> FindIncludes() =>
        Item.Includes.Select(playthrough.FindCard).OfType<ReferenceCard>().Distinct().ToList();

    private Goal? FindGoal() =>
        playthrough.Goals.FirstOrDefault(candidate =>
            string.Equals(candidate.Definition.Card, Id, StringComparison.OrdinalIgnoreCase));
}