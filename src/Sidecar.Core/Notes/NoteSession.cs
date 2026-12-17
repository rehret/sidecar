using System.Text;
using Sidecar.Core.IO;

namespace Sidecar.Core.Notes;

public enum DiskChange { None, Reloaded, Conflict, Deleted }

/// <summary>
/// One note open in the editor. The editor works in \n line endings; saving converts back to the
/// file's own line endings and encoding. Tracks whether the note was edited since it was last
/// loaded from disk, which decides what happens when another program changes the file.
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
    public bool EditedSinceLoad { get; private set; }
    public bool HasUnsavedEdits => ToDisk(EditorText) != diskText;

    public static NoteSession Open(string path)
    {
        var (text, format) = TextFile.Read(path);
        return new NoteSession(path, text, format);
    }

    public void Edit(string editorText)
    {
        if (editorText == EditorText) return;
        EditorText = editorText;
        EditedSinceLoad = true;
    }

    /// <summary>Writes the note when it differs from what's on disk.</summary>
    public void Save()
    {
        var text = ToDisk(EditorText);
        if (text == diskText) return;
        // A game rename moves the folder; writing here would bring the old folder back.
        if (!Directory.Exists(System.IO.Path.GetDirectoryName(Path)))
            throw new IOException("The note's folder no longer exists (was the game renamed or deleted?).");
        if (Equals(format.Encoding, Encoding.Latin1) && text.Any(c => c > 0xFF))
            format = format with { Encoding = new UTF8Encoding(false) };   // Latin-1 can't hold the new text
        TextFile.Write(Path, text, format);
        diskText = text;
    }

    /// <summary>
    /// Call when the file may have changed on disk. Untouched notes reload quietly; a note edited
    /// since it was loaded reports a conflict for the user to settle with KeepMine or LoadDisk.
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
        if (EditedSinceLoad) return DiskChange.Conflict;
        Load(text, newFormat);
        return DiskChange.Reloaded;
    }

    public void KeepMine()
    {
        diskText = "\0";   // force the write
        Save();
    }

    public void LoadDisk()
    {
        var (text, newFormat) = TextFile.Read(Path);
        Load(text, newFormat);
    }

    public void MovedTo(string newPath) => Path = newPath;

    private void Load(string text, TextFormat newFormat)
    {
        diskText = text;
        format = newFormat;
        EditorText = ToEditor(text);
        EditedSinceLoad = false;
    }

    private static string ToEditor(string text) => text.Replace("\r\n", "\n");
    private string ToDisk(string editorText) => format.Newline == "\n" ? editorText : TextFile.NormalizeNewlines(editorText, format.Newline);
}
