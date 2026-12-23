namespace Sidecar.App.ViewModels.Messages;

/// <summary>A link in the open note was followed.</summary>
/// <param name="Line">The line it's on, to come back to.</param>
public sealed record NoteLinkFollowed(string Text, int Line);
