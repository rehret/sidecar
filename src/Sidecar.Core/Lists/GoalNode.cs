namespace Sidecar.Core.Lists;

/// <summary>A goal, a card, or both when they're connected: what can include another.</summary>
/// <param name="Card">The card's id. Null for a goal without one, and when its card isn't there.</param>
public sealed record GoalNode(string? Card, GoalListDefinition? List = null, GoalDefinition? Entry = null)
{
    public string Key => Entry is null ? Card!.ToLowerInvariant() : $"{List!.File.ToLowerInvariant()}\n{Names.Key(Entry.Title)}";
    public bool Equals(GoalNode? other) => other is not null && Key == other.Key;
    public override int GetHashCode() => Key.GetHashCode();
}
