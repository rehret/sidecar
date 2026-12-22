namespace Sidecar.Core.Lists;

/// <summary>Where an entry stands. Working on is what a file without a place means.</summary>
/// <param name="Date">The day it got there. Null in files from before dates were kept.</param>
public sealed record EntryProgress(string List, string Title, GoalPlace Place = GoalPlace.Working, DateOnly? Date = null)
{
    public bool Done => Place == GoalPlace.Finished;

    /// <summary>Nice to haves used up on it since it was finished.</summary>
    public IReadOnlyList<SpentNeed> Spent { get; init; } = [];

    public bool IsEmpty => Place == GoalPlace.Working && Spent.Count == 0;
}
