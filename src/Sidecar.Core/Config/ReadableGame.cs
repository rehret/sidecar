namespace Sidecar.Core.Config;

/// <summary>A game whose game.yaml was read. Problems lists what in it isn't usable.</summary>
public sealed record ReadableGame(string FolderName, string FolderPath, GameConfig Config, IReadOnlyList<string> Problems)
    : GameEntry(FolderName, FolderPath, Problems)
{
    public override string DisplayName => string.IsNullOrWhiteSpace(Config.Name) ? FolderName : Config.Name;
}
