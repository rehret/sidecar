using Sidecar.Core.Lists.Goals;

namespace Sidecar.Core.Lists.Needs;

/// <summary>Something an entry needs. Kept: having it once covers every entry. Used up: each entry spends its own.</summary>
public sealed record Requirement(string Name, int? Amount, bool Consumed, IReadOnlyList<ListLink> Links)
{
    /// <summary>No amount means one.</summary>
    public int Count => Amount ?? 1;

    /// <summary>Belongs to its entry alone, such as a "Blueprint" that each has its own of.</summary>
    public bool GoalSpecific { get; init; }

    /// <summary>Nice to have: the entry can be finished without it.</summary>
    public bool Optional { get; init; }
}
