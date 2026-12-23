namespace Sidecar.Core.Reference;

/// <summary>One side of something including something else: a <see cref="GoalSide"/> or a <see cref="CardSide"/>.</summary>
public abstract record GoalOrCard
{
    public abstract string Name { get; }

    /// <summary>Its card, when it has one.</summary>
    public abstract ReferenceItem? Card { get; }
}
