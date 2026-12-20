namespace Sidecar.Core.Notes;

/// <summary>What a link means.</summary>
/// <param name="Heading">The heading after the name, if it has one.</param>
/// <param name="NameLength">How much of the link's text is the name.</param>
public sealed record NoteMatch(NoteTarget Target, string? Heading, int NameLength);
