namespace Sidecar.Core.Config;

/// <summary>A game whose game.yaml couldn't be read. Problems says why.</summary>
public sealed record UnreadableGame(string FolderName, string FolderPath, IReadOnlyList<string> Problems)
    : GameEntry(FolderName, FolderPath, Problems)
{
    public override string DisplayName => FolderName;
}
