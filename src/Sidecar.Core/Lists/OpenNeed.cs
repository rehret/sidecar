namespace Sidecar.Core.Lists;

/// <summary>A need gathered from every entry that has it.</summary>
/// <param name="Counted">Worth showing as a count rather than only a tick.</param>
public sealed record OpenNeed(NeedRef Need, int Have, int Total, bool Counted, bool UsedUp, IReadOnlyList<ListLink> Links, IReadOnlyList<string> For)
{
    public string Name => Need.Label;
    public bool Met => Have >= Total;
    public bool Nice { get; init; }

    /// <summary>Finished goals it would be used up on, with how many each still takes.</summary>
    public IReadOnlyList<(GameList List, string Title, int Amount)> ForFinished { get; init; } = [];
}
