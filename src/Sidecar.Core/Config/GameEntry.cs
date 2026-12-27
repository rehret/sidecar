using Sidecar.Core.IO;
using Sidecar.Core.Reference;

namespace Sidecar.Core.Config;

/// <summary>One folder under games/: a game whose game.yaml was read, or one whose game.yaml couldn't be.</summary>
public abstract record GameEntry(string FolderName, string FolderPath, IReadOnlyList<string> Problems)
{
    public string GameYamlPath => System.IO.Path.Combine(FolderPath, GameLibrary.GameFileName);
    public string NotesPath => System.IO.Path.Combine(FolderPath, GameLibrary.NotesFolderName);
    public abstract string DisplayName { get; }

    private static readonly string[] TextExtensions = [".md", ".txt", ".yaml", ".yml"];

    /// <summary>
    /// The pictures in notes/pictures and reference/pictures whose file name no text, list or reference file in
    /// the game mentions. A name anywhere counts, so a picture is kept rather than lost when in doubt.
    /// </summary>
    public IReadOnlyList<UnusedPicture> FindUnusedPictures()
    {
        var folders = new[] { System.IO.Path.Combine(NotesPath, PastedPictures.FolderName), System.IO.Path.Combine(FolderPath, ReferenceFiles.FolderName, ReferenceFiles.PicturesFolder) };
        var pictures = folders.Where(Directory.Exists).SelectMany(Directory.EnumerateFiles).Where(IsPicture).ToList();
        if (pictures.Count == 0) return [];
        var texts = string.Join("\n", Directory.EnumerateFiles(FolderPath, "*", SearchOption.AllDirectories).Where(IsText).Select(ReadText));
        return pictures.Where(p => !IsMentioned(texts, System.IO.Path.GetFileName(p)))
            .Select(p => new UnusedPicture(DisplayName, p, new FileInfo(p).Length))
            .OrderBy(p => p.Path, StringComparer.OrdinalIgnoreCase)
            .ToList();
    }

    private static bool IsPicture(string path) => ReferenceItem.KindOf(path) == ReferenceKind.Picture;

    private static bool IsText(string path) => TextExtensions.Contains(System.IO.Path.GetExtension(path), StringComparer.OrdinalIgnoreCase);

    /// <summary>A text that can't be read stops the search, since the pictures it uses would look unused.</summary>
    private static string ReadText(string path)
    {
        try { return TextFile.Decode(ReferenceFiles.Read(path)).Text; }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException) { throw new IOException($"Couldn't read {System.IO.Path.GetFileName(path)}, so Sidecar can't tell which pictures it uses: {e.Message}", e); }
    }

    /// <summary>As written, or with its spaces and other characters escaped the way a link writes them.</summary>
    private static bool IsMentioned(string texts, string name) =>
        texts.Contains(name, StringComparison.OrdinalIgnoreCase)
        || texts.Contains(Uri.EscapeDataString(name), StringComparison.OrdinalIgnoreCase)
        || texts.Contains(name.Replace(" ", "%20"), StringComparison.OrdinalIgnoreCase);
}
