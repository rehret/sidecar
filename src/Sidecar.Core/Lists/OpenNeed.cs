namespace Sidecar.Core.Lists;

/// <summary>A need gathered from every entry that has it.</summary>
/// <param name="Counted">Worth showing as a count rather than only a tick.</param>
public sealed record OpenNeed(string Name, int Have, int Total, bool Counted, bool UsedUp, IReadOnlyList<ListLink> Links, IReadOnlyList<string> For)
{
    public bool Met => Have >= Total;
}
