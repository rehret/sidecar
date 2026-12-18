namespace Sidecar.Core.Lists;

/// <summary>One list file. Its file name is its identity; Name is only what it's called.</summary>
/// <param name="Shared">Used by every playthrough, rather than belonging to one.</param>
/// <param name="Readable">False when the file couldn't be read, so its entries are missing rather than absent.</param>
public sealed record GameList(
    string File, string Path, string Name, bool Shared, IReadOnlyList<string> Stages,
    IReadOnlyList<ListEntry> Entries, IReadOnlyList<string> Problems, bool Readable = true);
