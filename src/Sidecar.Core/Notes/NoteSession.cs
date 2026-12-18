using System.Text;
using Sidecar.Core.IO;

namespace Sidecar.Core.Notes;

public enum DiskChange { None, Reloaded, Conflict, Deleted }

public enum SaveResult { Unchanged, Saved, Conflict, Failed }

/// <summary>
/// One note open in the editor. The editor works in \n line endings; saving converts back to the
/// file's own line endings and encoding. Sidecar never overwrites a change another program made
/// that it hasn't seen: when the file changed and the editor holds unsaved text, that's a
/// conflict for the user to settle.
/// </summary>
public sealed class NoteSession
{
    private string diskText;      // the file's text as last read or written by Sidecar, original line endings
    private TextFormat format;

    private NoteSession(string path, string diskText, TextFormat format)
    {
        Path = path;
        this.diskText = diskText;
        this.format = format;
        EditorText = ToEditor(diskText);
    }

    public string Path { get; private set; }
    public string EditorText { get; private set; }
    public bool HasUnsavedEdits => ToDisk(EditorText) != diskText;

    public static NoteSession Open(string path)
    {
        var (text, format) = TextFile.Read(path);
        return new NoteSession(path, text, format);
    }

    public void Edit(string editorText) => EditorText = editorText;

    /// <summary>Writes unsaved text, unless the file changed since Sidecar last read or wrote it.</summary>
    public SaveResult Save()
    {
        if (!HasUnsavedEdits) return SaveResult.Unchanged;
        // A game rename moves the folder; writing here would bring the old folder back.
        if (!Directory.Exists(System.IO.Path.GetDirectoryName(Path)))
            throw new IOException("The note's folder no longer exists (was the game renamed or deleted?).");
        if (File.Exists(Path) && TextFile.Read(Path).Text != diskText) return SaveResult.Conflict;
        Write();
        return SaveResult.Saved;
    }

    /// <summary>
    /// Call when the file may have changed on disk. With no unsaved text the note reloads quietly
    /// (anything typed earlier is already in the file); with unsaved text it's a conflict.
    /// Sidecar's own saves read back unchanged and report None.
    /// </summary>
    public DiskChange CheckDisk()
    {
        if (!File.Exists(Path)) return DiskChange.Deleted;
        string text;
        TextFormat newFormat;
        try { (text, newFormat) = TextFile.Read(Path); }
        catch (IOException) { return DiskChange.None; }   // still being written; the next change event retries
        if (text == diskText) return DiskChange.None;
        if (HasUnsavedEdits) return DiskChange.Conflict;
        Load(text, newFormat);
        return DiskChange.Reloaded;
    }

    /// <summary>Settles a conflict for the editor's text: the version on disk goes to the Recycle Bin first.</summary>
    public void KeepMine(IRecycleBin recycleBin)
    {
        if (File.Exists(Path)) recycleBin.Delete(Path);
        Write();
    }

    /// <summary>Settles a conflict for the version on disk; the editor's text is dropped.</summary>
    public void LoadDisk()
    {
        var (text, newFormat) = TextFile.Read(Path);
        Load(text, newFormat);
    }

    /// <summary>Saves the editor's text as "&lt;title&gt; (Sidecar copy).md" beside the note, or in the given folder, for when no one can be asked.</summary>
    public string SaveCopy(string? inFolder = null)
    {
        var folder = inFolder ?? System.IO.Path.GetDirectoryName(Path)!;
        var copy = NoteFiles.Create(folder, NoteFiles.Title(Path) + " (Sidecar copy)");
        TextFile.Write(copy, ToDisk(EditorText), format);
        return copy;
    }

    public void MovedTo(string newPath) => Path = newPath;

    private void Write()
    {
        var text = ToDisk(EditorText);
        if (Equals(format.Encoding, Encoding.Latin1) && text.Any(c => c > 0xFF))
            format = format with { Encoding = new UTF8Encoding(false) };   // Latin-1 can't hold the new text
        TextFile.Write(Path, text, format);
        diskText = text;
    }

    private void Load(string text, TextFormat newFormat)
    {
        diskText = text;
        format = newFormat;
        EditorText = ToEditor(text);
    }

    private static string ToEditor(string text) => text.Replace("\r\n", "\n");
    private string ToDisk(string editorText) => format.Newline == "\n" ? editorText : TextFile.NormalizeNewlines(editorText, format.Newline);
}
