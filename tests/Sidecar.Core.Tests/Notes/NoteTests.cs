using System.Text;
using Sidecar.Core.Notes;

namespace Sidecar.Core.Tests.Notes;

public class NoteFilesTests
{
    [Fact]
    public void Lists_md_files_by_name_and_creates_unique_titles()
    {
        using var dir = new TempDir();
        var notes = dir.Combine("notes");
        NoteFiles.Create(notes, "Bosses");
        NoteFiles.Create(notes, "bosses");
        NoteFiles.Create(notes, "a: b?");
        File.WriteAllText(Path.Combine(notes, "skip.txt"), "");
        Assert.Equal(["a_ b_", "Bosses", "bosses 2"], NoteFiles.List(notes).Select(NoteFiles.Title));
    }

    [Fact]
    public void Rename_refuses_a_taken_title_but_allows_a_case_change()
    {
        using var dir = new TempDir();
        var a = NoteFiles.Create(dir.Path, "A");
        NoteFiles.Create(dir.Path, "B");
        Assert.Throws<IOException>(() => NoteFiles.Rename(a, "B"));
        var lower = NoteFiles.Rename(a, "a");
        Assert.Equal("a.md", Path.GetFileName(lower));
        Assert.Equal("a.md", Path.GetFileName(Directory.GetFiles(dir.Path, "a.md").Single()));
    }

    [Fact]
    public void Missing_folder_lists_nothing() => Assert.Empty(NoteFiles.List(@"Z:\does\not\exist"));
}

public class NoteSessionTests
{
    private static string Note(TempDir dir, byte[] bytes)
    {
        var path = dir.Combine("n.md");
        File.WriteAllBytes(path, bytes);
        return path;
    }

    [Fact]
    public void Saving_keeps_crlf_and_bom_and_skips_unchanged_text()
    {
        using var dir = new TempDir();
        var path = Note(dir, [0xEF, 0xBB, 0xBF, .. "a\r\nb\r\n"u8]);
        var note = NoteSession.Open(path);
        Assert.Equal("a\nb\n", note.EditorText);

        var stamp = File.GetLastWriteTimeUtc(path);
        note.Save();
        Assert.Equal(stamp, File.GetLastWriteTimeUtc(path));

        note.Edit("a\nB\n");
        Assert.True(note.HasUnsavedEdits);
        note.Save();
        Assert.Equal([0xEF, 0xBB, 0xBF, .. "a\r\nB\r\n"u8], File.ReadAllBytes(path));
        Assert.False(note.HasUnsavedEdits);
    }

    [Fact]
    public void Own_save_is_not_an_outside_change()
    {
        using var dir = new TempDir();
        var note = NoteSession.Open(Note(dir, "x"u8.ToArray()));
        note.Edit("y");
        note.Save();
        Assert.Equal(DiskChange.None, note.CheckDisk());
    }

    [Fact]
    public void Untouched_note_reloads_when_changed_outside()
    {
        using var dir = new TempDir();
        var path = Note(dir, "x"u8.ToArray());
        var note = NoteSession.Open(path);
        File.WriteAllText(path, "from obsidian");
        Assert.Equal(DiskChange.Reloaded, note.CheckDisk());
        Assert.Equal("from obsidian", note.EditorText);
    }

    [Fact]
    public void Edited_note_reports_a_conflict_and_either_side_can_win()
    {
        using var dir = new TempDir();
        var path = Note(dir, "x"u8.ToArray());
        var note = NoteSession.Open(path);
        note.Edit("mine");
        note.Save();
        File.WriteAllText(path, "theirs");

        Assert.Equal(DiskChange.Conflict, note.CheckDisk());
        note.KeepMine();
        Assert.Equal("mine", File.ReadAllText(path));

        File.WriteAllText(path, "theirs again");
        Assert.Equal(DiskChange.Conflict, note.CheckDisk());
        note.LoadDisk();
        Assert.Equal("theirs again", note.EditorText);
        Assert.False(note.EditedSinceLoad);
    }

    [Fact]
    public void Save_refuses_when_the_folder_was_moved_away()
    {
        using var dir = new TempDir();
        var folder = dir.Combine("game", "notes");
        Directory.CreateDirectory(folder);
        var path = Path.Combine(folder, "n.md");
        File.WriteAllText(path, "x");
        var note = NoteSession.Open(path);
        note.Edit("y");
        Directory.Move(dir.Combine("game"), dir.Combine("renamed"));
        Assert.Throws<IOException>(note.Save);
        Assert.False(Directory.Exists(dir.Combine("game")));
    }

    [Fact]
    public void Deleted_file_is_reported()
    {
        using var dir = new TempDir();
        var path = Note(dir, "x"u8.ToArray());
        var note = NoteSession.Open(path);
        File.Delete(path);
        Assert.Equal(DiskChange.Deleted, note.CheckDisk());
    }

    [Fact]
    public void Latin1_note_switches_to_utf8_only_when_new_text_needs_it()
    {
        using var dir = new TempDir();
        var path = Note(dir, [(byte)'c', (byte)'a', (byte)'f', 0xE9]);
        var note = NoteSession.Open(path);
        Assert.Equal("café", note.EditorText);
        note.Edit("café!");
        note.Save();
        Assert.Equal([(byte)'c', (byte)'a', (byte)'f', 0xE9, (byte)'!'], File.ReadAllBytes(path));
        note.Edit("café 🎮");
        note.Save();
        Assert.Equal("café 🎮", Encoding.UTF8.GetString(File.ReadAllBytes(path)));
    }
}
