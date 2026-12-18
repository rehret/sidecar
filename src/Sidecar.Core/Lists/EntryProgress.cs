namespace Sidecar.Core.Lists;

/// <summary>Where an entry stands. Done is written with the last stage, so it holds if the stages later change.</summary>
public sealed record EntryProgress(string List, string Title, string? Stage, bool Done);
