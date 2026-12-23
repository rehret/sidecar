namespace Sidecar.Core.Lists.Needs;

/// <summary>What one goal needs of something, with a name written twice counted together.</summary>
public sealed record GoalRequirement(ItemKey Item, int Count, bool Consumed, bool Optional)
{
    public string Name => Item.Name;
}
