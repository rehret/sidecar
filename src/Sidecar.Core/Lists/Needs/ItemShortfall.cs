using Sidecar.Core.Lists.Goals;

namespace Sidecar.Core.Lists.Needs;

/// <summary>A need gathered from every entry that has it.</summary>
/// <param name="Counted">Worth showing as a count rather than only a tick.</param>
public sealed record ItemShortfall(ItemKey Item, int Have, int Total, bool Counted, bool Consumed, IReadOnlyList<ListLink> Links, IReadOnlyList<string> For)
{
    public string Name => Item.Shown;
    /// <summary>What finished goals take isn't there until it's used on them, however much is held.</summary>
    public bool Met => Have >= Total && !TakenByFinished;
    public bool TakenByFinished => Consumed && ForFinished.Count > 0;
    public bool Optional { get; init; }

    /// <summary>Finished goals it would be used up on, with how many each still takes.</summary>
    public IReadOnlyList<(GoalListDefinition List, string Title, int Amount)> ForFinished { get; init; } = [];
}
