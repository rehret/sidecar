namespace Sidecar.Core.Lists.Goals;

/// <summary>
/// Everything a goal or card includes, at any depth. A card connected to a goal stands for that goal; a card without
/// one is passed through to what it includes. A loop written by hand stops where it started.
/// </summary>
internal sealed class IncludeWalk
{
    private readonly Func<Goal, bool> follow;
    private readonly HashSet<GoalId> seenGoals = [];
    private readonly HashSet<ReferenceCard> seenCards = [];

    private IncludeWalk(Func<Goal, bool> follow) => this.follow = follow;

    /// <summary>The goals found, in the order the walk reached them.</summary>
    public List<Goal> Goals { get; } = [];

    /// <summary>The cards without a goal that the walk passed through.</summary>
    public HashSet<ReferenceCard> Cards { get; } = [];

    /// <param name="follow">Which goals to count and go into. Cards without a goal are always gone into.</param>
    public static IncludeWalk From(Goal start, Func<Goal, bool> follow)
    {
        var walk = new IncludeWalk(follow);
        walk.seenGoals.Add(start.Id);
        walk.VisitGoal(start);
        return walk;
    }

    /// <param name="follow">Which goals to count and go into. Cards without a goal are always gone into.</param>
    public static IncludeWalk From(ReferenceCard start, Func<Goal, bool> follow)
    {
        if (start.Goal is { } goal) return From(goal, follow);
        var walk = new IncludeWalk(follow);
        walk.seenCards.Add(start);
        walk.VisitCard(start);
        return walk;
    }

    /// <summary>What its card includes comes first, then the goals it names by title.</summary>
    private void VisitGoal(Goal goal)
    {
        if (goal.Card is { } card) VisitCard(card);
        foreach (var title in goal.Definition.Includes)
        {
            if (goal.List.FindGoal(title) is { } included) TryGoal(included);
        }
    }

    private void VisitCard(ReferenceCard card)
    {
        foreach (var included in card.IncludesAsWritten)
        {
            if (included.Goal is { } goal) TryGoal(goal);
            else if (seenCards.Add(included))
            {
                Cards.Add(included);
                VisitCard(included);
            }
        }
    }

    private void TryGoal(Goal goal)
    {
        if (!follow(goal)) return;
        if (!seenGoals.Add(goal.Id)) return;
        Goals.Add(goal);
        VisitGoal(goal);
    }
}