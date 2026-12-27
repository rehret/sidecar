namespace Sidecar.Core.Config;

/// <summary>A picture in a game's pictures folders that nothing in the game names.</summary>
/// <param name="Game">The game's name, as Sidecar shows it.</param>
public sealed record UnusedPicture(string Game, string Path, long Bytes);
