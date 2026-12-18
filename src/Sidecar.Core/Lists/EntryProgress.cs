namespace Sidecar.Core.Lists;

/// <summary>Where an entry stands: a stage, or done in a list without stages.</summary>
/// <param name="Date">The day it got there. Null in files from before dates were kept.</param>
public sealed record EntryProgress(string List, string Title, string? Stage, bool Done, DateOnly? Date = null);
