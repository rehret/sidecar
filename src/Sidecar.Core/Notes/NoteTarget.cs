namespace Sidecar.Core.Notes;

/// <summary>Something a link in a note can lead to.</summary>
/// <param name="Where">A note's path, a card's file or address, or the file of a goal's list.</param>
public sealed record NoteTarget(NoteTargetKind Kind, string Name, string Where);
