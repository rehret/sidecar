namespace Sidecar.Core.Config;

/// <summary>One folder under games/: a game whose game.yaml was read, or one whose game.yaml couldn't be.</summary>
public abstract record GameEntry(string FolderName, string FolderPath, IReadOnlyList<string> Problems)
{
    public string GameYamlPath => System.IO.Path.Combine(FolderPath, GameLibrary.GameFileName);
    public string NotesPath => System.IO.Path.Combine(FolderPath, GameLibrary.NotesFolderName);
    public abstract string DisplayName { get; }
}
