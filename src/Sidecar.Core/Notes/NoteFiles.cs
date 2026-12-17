namespace Sidecar.Core.Notes;

/// <summary>A game's notes: the .md files in its notes folder, titled by file name.</summary>
public static class NoteFiles
{
    public const string Extension = ".md";

    public static IReadOnlyList<string> List(string notesFolder) =>
        Directory.Exists(notesFolder)
            ? Directory.EnumerateFiles(notesFolder, "*" + Extension)
                .Where(p => string.Equals(Path.GetExtension(p), Extension, StringComparison.OrdinalIgnoreCase))
                .OrderBy(Title, StringComparer.CurrentCultureIgnoreCase)
                .ToList()
            : [];

    public static string Title(string path) => Path.GetFileNameWithoutExtension(path);

    /// <summary>A file name for a title: characters Windows won't allow become "_".</summary>
    public static string FileName(string title)
    {
        var invalid = Path.GetInvalidFileNameChars();
        var clean = new string(title.Trim().Select(c => invalid.Contains(c) ? '_' : c).ToArray()).TrimEnd('.', ' ');
        return (clean.Length == 0 ? "Untitled" : clean) + Extension;
    }

    /// <summary>Creates an empty note, adding " 2", " 3"... when the title is taken. Returns its path.</summary>
    public static string Create(string notesFolder, string title)
    {
        Directory.CreateDirectory(notesFolder);
        var baseName = Path.GetFileNameWithoutExtension(FileName(title));
        var path = Path.Combine(notesFolder, baseName + Extension);
        for (var n = 2; File.Exists(path); n++) path = Path.Combine(notesFolder, $"{baseName} {n}{Extension}");
        using (new FileStream(path, FileMode.CreateNew)) { }
        return path;
    }

    /// <summary>Renames a note; throws IOException when another note has the new title.</summary>
    public static string Rename(string path, string newTitle)
    {
        var target = Path.Combine(Path.GetDirectoryName(path)!, FileName(newTitle));
        if (string.Equals(target, path, StringComparison.Ordinal)) return path;
        if (File.Exists(target) && !string.Equals(target, path, StringComparison.OrdinalIgnoreCase))
            throw new IOException($"A note called \"{Title(target)}\" already exists.");
        File.Move(path, target);
        return target;
    }
}

public interface IRecycleBin
{
    void Delete(string path);
    void DeleteFolder(string path);
}

public sealed class WindowsRecycleBin : IRecycleBin
{
    public void Delete(string path) =>
        Microsoft.VisualBasic.FileIO.FileSystem.DeleteFile(path,
            Microsoft.VisualBasic.FileIO.UIOption.OnlyErrorDialogs,
            Microsoft.VisualBasic.FileIO.RecycleOption.SendToRecycleBin);

    public void DeleteFolder(string path) =>
        Microsoft.VisualBasic.FileIO.FileSystem.DeleteDirectory(path,
            Microsoft.VisualBasic.FileIO.UIOption.OnlyErrorDialogs,
            Microsoft.VisualBasic.FileIO.RecycleOption.SendToRecycleBin);
}
