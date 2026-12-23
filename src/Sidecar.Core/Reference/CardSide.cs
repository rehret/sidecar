namespace Sidecar.Core.Reference;

/// <summary>A card that has no goal here.</summary>
public sealed record CardSide(ReferenceItem Card) : GoalOrCard
{
    public override ReferenceItem Card { get; } = Card;

    public override string Name => Card.Name;
}
