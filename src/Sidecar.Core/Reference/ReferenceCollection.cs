namespace Sidecar.Core.Reference;

/// <summary>What a game's reference folder and index hold.</summary>
/// <param name="Items">The last added first: by date, and on one day the one furthest down the index. Those without a date come last.</param>
/// <param name="Readable">False when the index couldn't be read: nothing is shown as missing from it, and nothing may be changed.</param>
public sealed record ReferenceCollection(IReadOnlyList<ReferenceItem> Items, IReadOnlyList<string> Problems, bool Readable = true);
