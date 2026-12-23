using Sidecar.Core.Lists;

namespace Sidecar.Core.Reference;

/// <summary>A goal, with its card when it has one.</summary>
public sealed record GoalSide(GoalListDefinition List, string Title, ReferenceItem? Card = null) : GoalOrCard
{
    public override ReferenceItem? Card { get; } = Card;

    public override string Name => Title;
}
