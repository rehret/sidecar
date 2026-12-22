namespace Sidecar.Core.Lists;

/// <summary>Where an entry stands: the heading it's under in the progress file.</summary>
/// <param name="Date">The day it got there. Null in files from before dates were kept.</param>
public sealed record EntryProgress(string List, string Title, GoalPlace Place, DateOnly? Date = null)
{
    public bool Done => Place == GoalPlace.Finished;

    /// <summary>Nice to haves used up on it since it was finished.</summary>
    public IReadOnlyList<SpentNeed> Spent { get; init; } = [];
}
