namespace Sidecar.Core.Lists;

/// <summary>Where an entry stands: a stage, or done in a list without stages.</summary>
/// <param name="Date">The day it got there. Null in files from before dates were kept.</param>
public sealed record EntryProgress(string List, string Title, string? Stage, bool Done, DateOnly? Date = null)
{
    /// <summary>Being worked on, or put in Later. Null when neither was ever said.</summary>
    public bool? Working { get; init; }

    /// <summary>Nice to haves used up on it since it was finished.</summary>
    public IReadOnlyList<SpentNeed> Spent { get; init; } = [];

    public bool IsEmpty => Stage is null && !Done && Working is null && Spent.Count == 0;
}
