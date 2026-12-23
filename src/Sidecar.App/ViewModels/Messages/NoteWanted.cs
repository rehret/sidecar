namespace Sidecar.App.ViewModels.Messages;

/// <summary>A note should open beside home.</summary>
/// <param name="Line">The line to bring into view, counted from 0.</param>
public sealed record NoteWanted(string Path, int? Line = null);
