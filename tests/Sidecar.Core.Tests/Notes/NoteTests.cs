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
        Assert.Equal(SaveResult.Unchanged, note.Save());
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
        Assert.Equal(SaveResult.Saved, note.Save());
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

    private sealed class FakeBin : IRecycleBin
    {
        public List<string> Recycled { get; } = [];
        public void Delete(string path) { Recycled.Add(File.ReadAllText(path)); File.Delete(path); }
        public void DeleteFolder(string path) => throw new NotSupportedException();
    }

    [Fact]
    public void Saved_edits_then_an_outside_change_reloads_quietly()
    {
        using var dir = new TempDir();
        var path = Note(dir, "x"u8.ToArray());
        var note = NoteSession.Open(path);
        note.Edit("mine");
        Assert.Equal(SaveResult.Saved, note.Save());
        File.WriteAllText(path, "theirs");
        Assert.Equal(DiskChange.Reloaded, note.CheckDisk());
        Assert.Equal("theirs", note.EditorText);
    }

    [Fact]
    public void Unsaved_edits_and_an_outside_change_conflict_and_either_side_can_win_without_losing_the_other()
    {
        using var dir = new TempDir();
        var path = Note(dir, "x"u8.ToArray());
        var note = NoteSession.Open(path);
        var bin = new FakeBin();

        note.Edit("mine");
        File.WriteAllText(path, "theirs");
        Assert.Equal(DiskChange.Conflict, note.CheckDisk());
        note.KeepMine(bin);
        Assert.Equal("mine", File.ReadAllText(path));
        Assert.Equal(["theirs"], bin.Recycled);

        note.Edit("mine again");
        File.WriteAllText(path, "theirs again");
        Assert.Equal(DiskChange.Conflict, note.CheckDisk());
        note.LoadDisk();
        Assert.Equal("theirs again", note.EditorText);
        Assert.False(note.HasUnsavedEdits);
    }

    [Fact]
    public void Autosave_never_overwrites_a_change_it_has_not_seen()
    {
        using var dir = new TempDir();
        var path = Note(dir, "x"u8.ToArray());
        var note = NoteSession.Open(path);
        note.Edit("mine");
        File.WriteAllText(path, "theirs");   // lands before the watcher's check runs
        Assert.Equal(SaveResult.Conflict, note.Save());
        Assert.Equal("theirs", File.ReadAllText(path));
        Assert.True(note.HasUnsavedEdits);
    }

    [Fact]
    public void A_conflict_copy_keeps_my_text_beside_the_note()
    {
        using var dir = new TempDir();
        var path = Note(dir, "x"u8.ToArray());
        var note = NoteSession.Open(path);
        note.Edit("mine");
        var copy = note.SaveCopy();
        Assert.Equal("n (Sidecar copy).md", Path.GetFileName(copy));
        Assert.Equal("mine", File.ReadAllText(copy));
        Assert.Equal("x", File.ReadAllText(path));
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
        Assert.Throws<IOException>(() => note.Save());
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
