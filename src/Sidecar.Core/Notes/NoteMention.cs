namespace Sidecar.Core.Notes;

/// <summary>A note that links to something.</summary>
/// <param name="Line">The line of the first link, from 0.</param>
/// <param name="Text">What that line says.</param>
public sealed record NoteMention(string Path, int Line, string Text)
{
    public string Title => NoteFiles.Title(Path);
}
