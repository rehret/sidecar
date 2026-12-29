namespace Sidecar.App.Services.Dialogs;

/// <summary>The game a shared file goes into.</summary>
/// <param name="Folder">The folder name of one of the person's games, or null for a new game.</param>
public sealed record SharedGameTarget(string? Folder);
