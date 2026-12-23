using Sidecar.Core.Config;
using Sidecar.Core.Notes;

namespace Sidecar.Core.Tests.Config;

public class GameEditorTests
{
    private sealed class FakeBin : IRecycleBin
    {
        public List<string> Deleted { get; } = [];
        public void Delete(string path) => Deleted.Add(path);
        public void DeleteFolder(string path) => Deleted.Add(path);
    }

    private static GameConfig Read(TempDir dir, string folder) => Assert.IsType<ReadableGame>(GameLibrary.LoadGame(dir.Combine("games", folder))).Config;

    [Fact]
    public void Create_then_add_edit_move_and_remove_pages_and_apps()
    {
        using var dir = new TempDir();
        var editor = new GameEditor(dir.Path, new FakeBin());
        var folder = editor.CreateGame("Elden Ring");
        Assert.Equal("elden-ring", folder);
        Assert.Equal("elden-ring-2", editor.CreateGame("Elden Ring"));

        editor.AddPage(folder, new() { Title = "Wiki", Url = "https://a" });
        editor.AddPage(folder, new() { Title = "Map", Url = "https://b" });
        editor.UpdatePage(folder, 1, new() { Title = "Map", Url = "https://b" }, new() { Title = "Map 2", Url = "https://b2" });
        editor.MovePage(folder, 1, 0, new() { Title = "Map 2", Url = "https://b2" });
        editor.AddApp(folder, new() { Name = "Tool", Path = @"C:\t.exe", Args = ["-a"], Autostart = true });
        editor.UpdateApp(folder, 0, new() { Name = "Tool", Path = @"C:\t.exe", Args = ["-a"], Autostart = true },
            new() { Name = "Tool", Path = @"C:\t.exe", Args = [], Autostart = false });
        editor.SetProcess(folder, "eldenring.exe");

        var config = Read(dir, folder);
        Assert.Equal(["Map 2", "Wiki"], config.Pages.Select(p => p.Title));
        Assert.Empty(config.Apps[0].Args);
        Assert.False(config.Apps[0].Autostart);
        Assert.Equal("eldenring.exe", config.Process);

        editor.RemovePage(folder, 0, new() { Title = "Map 2", Url = "https://b2" });
        editor.RemoveApp(folder, 0, config.Apps[0]);
        editor.SetProcess(folder, null);
        config = Read(dir, folder);
        Assert.Equal(["Wiki"], config.Pages.Select(p => p.Title));
        Assert.Empty(config.Apps);
        Assert.Null(config.Process);
    }

    [Fact]
    public void Item_edits_refuse_when_the_file_changed_underneath()
    {
        using var dir = new TempDir();
        var editor = new GameEditor(dir.Path, new FakeBin());
        var folder = editor.CreateGame("G");
        editor.AddPage(folder, new() { Title = "A", Url = "https://a" });
        var stale = new PageConfig { Title = "A", Url = "https://a" };
        File.WriteAllText(dir.Combine("games", folder, "game.yaml"), "name: G\npages:\n  - title: Other\n    url: https://o\n");
        Assert.Throws<GameChangedException>(() => editor.RemovePage(folder, 0, stale));
        Assert.Equal("Other", Read(dir, folder).Pages[0].Title);
    }

    [Fact]
    public void Rename_moves_the_folder_and_keeps_notes_and_comments()
    {
        using var dir = new TempDir();
        var editor = new GameEditor(dir.Path, new FakeBin());
        var folder = editor.CreateGame("Elden Ring");
        File.AppendAllText(dir.Combine("games", folder, "game.yaml"), "# keep me\n");
        NoteFiles.Create(dir.Combine("games", folder, "notes"), "Bosses");

        var renamed = editor.RenameGame(folder, "Elden Ring: Nightreign", out var problem);

        Assert.Null(problem);
        Assert.Equal("elden-ring-nightreign", renamed);
        Assert.False(Directory.Exists(dir.Combine("games", folder)));
        Assert.True(File.Exists(dir.Combine("games", renamed, "notes", "Bosses.md")));
        Assert.Contains("# keep me", File.ReadAllText(dir.Combine("games", renamed, "game.yaml")));
        Assert.Equal("Elden Ring: Nightreign", Read(dir, renamed).Name);
    }

    [Fact]
    public void Rename_to_a_name_with_the_same_slug_keeps_the_folder_and_case_changes_work()
    {
        using var dir = new TempDir();
        var editor = new GameEditor(dir.Path, new FakeBin());
        var folder = editor.CreateGame("Hades");
        Assert.Equal("hades", editor.RenameGame(folder, "HADES", out _));

        Directory.Move(dir.Combine("games", "hades"), dir.Combine("games", "Hades-Old"));
        Assert.Equal("hades-old", editor.RenameGame("Hades-Old", "Hades Old", out var problem));
        Assert.Null(problem);
        Assert.Equal(["hades-old"], Directory.GetDirectories(dir.Combine("games")).Select(Path.GetFileName));
    }

    [Fact]
    public void Rename_reports_a_locked_folder_and_still_changes_the_name()
    {
        using var dir = new TempDir();
        var editor = new GameEditor(dir.Path, new FakeBin());
        var folder = editor.CreateGame("Locked");
        var notes = dir.Combine("games", folder, "notes");
        var note = NoteFiles.Create(notes, "open");
        string renamed, problem;
        using (new FileStream(note, FileMode.Open, FileAccess.Read, FileShare.None))
            renamed = editor.RenameGame(folder, "Unlocked", out problem!);
        Assert.Equal(folder, renamed);
        Assert.NotNull(problem);
        Assert.Equal("Unlocked", Read(dir, folder).Name);
    }

    [Fact]
    public void Validation_rejects_bad_input_before_writing()
    {
        using var dir = new TempDir();
        var editor = new GameEditor(dir.Path, new FakeBin());
        Assert.Throws<ArgumentException>(() => editor.CreateGame("  "));
        var folder = editor.CreateGame("G");
        Assert.Throws<ArgumentException>(() => editor.AddPage(folder, new() { Title = "x", Url = "file:///c:/x" }));
        Assert.Throws<ArgumentException>(() => editor.AddApp(folder, new() { Name = "x" }));
    }

    [Fact]
    public void Delete_sends_the_folder_to_the_recycle_bin()
    {
        using var dir = new TempDir();
        var bin = new FakeBin();
        var editor = new GameEditor(dir.Path, bin);
        var folder = editor.CreateGame("G");
        editor.DeleteGame(folder);
        Assert.Equal([dir.Combine("games", folder)], bin.Deleted);
    }
}
