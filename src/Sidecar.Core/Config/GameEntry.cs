namespace Sidecar.Core.Config;

/// <summary>One folder under games/. Config is null when game.yaml failed to load; Problems says why.</summary>
public sealed record GameEntry(string FolderName, string FolderPath, GameConfig? Config, IReadOnlyList<string> Problems)
{
    public string GameYamlPath => System.IO.Path.Combine(FolderPath, GameLibrary.GameFileName);
    public string NotesPath => System.IO.Path.Combine(FolderPath, GameLibrary.NotesFolderName);
    public string DisplayName => string.IsNullOrWhiteSpace(Config?.Name) ? FolderName : Config!.Name;
}
