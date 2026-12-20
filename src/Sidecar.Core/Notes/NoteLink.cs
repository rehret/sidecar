namespace Sidecar.Core.Notes;

/// <summary>A link in a note's text: [[Name]], [[Name#Heading]] or [[Name|shown text]].</summary>
/// <param name="Text">The name, with its heading.</param>
/// <param name="At">Where that starts in the note's text.</param>
/// <param name="Line">The line it's on, from 0.</param>
public sealed record NoteLink(string Text, int At, int Line);
