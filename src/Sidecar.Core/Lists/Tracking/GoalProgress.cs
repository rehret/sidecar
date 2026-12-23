using Sidecar.Core.Lists.Goals;
using Sidecar.Core.Lists.Needs;

namespace Sidecar.Core.Lists.Tracking;

/// <summary>Where an entry stands. Its record always says its place.</summary>
/// <param name="Date">The day it got there. Null in files from before dates were kept.</param>
public sealed record GoalProgress(string List, string Title, GoalPlace Place, DateOnly? Date = null)
{
    public bool Done => Place == GoalPlace.Finished;

    /// <summary>A place Sidecar doesn't know, kept as written (empty when there was none) until the user sets one.</summary>
    public string? OddPlace { get; init; }

    /// <summary>Nice to haves used up on it since it was finished.</summary>
    public IReadOnlyList<SpentNeed> Spent { get; init; } = [];

    /// <summary>Worked on and nothing more: what a goal with no record would be too.</summary>
    public bool IsPlain => Place == GoalPlace.Working && OddPlace is null && Spent.Count == 0;
}
