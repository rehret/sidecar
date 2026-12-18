namespace Sidecar.Core.Lists;

/// <summary>Where an entry stands: a stage, or done in a list without stages.</summary>
public sealed record EntryProgress(string List, string Title, string? Stage, bool Done);
