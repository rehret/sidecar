namespace Sidecar.Core.Lists;

/// <summary>Something an entry needs. Kept: having it once covers every entry. Used up: each entry spends its own.</summary>
public sealed record Need(string Name, int? Amount, bool UsedUp, IReadOnlyList<ListLink> Links)
{
    /// <summary>No amount means one.</summary>
    public int Count => Amount ?? 1;
}
