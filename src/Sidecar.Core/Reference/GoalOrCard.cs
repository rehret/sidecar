using Sidecar.Core.Lists;

namespace Sidecar.Core.Reference;

/// <summary>One side of something including something else: a card, a goal, or a goal with its card.</summary>
public sealed record GoalOrCard(ReferenceItem? Card, GoalListDefinition? List = null, string? Title = null)
{
    public string Name => Title ?? Card!.Name;
}
