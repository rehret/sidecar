using Sidecar.Core.Config;
using Sidecar.Core.Notes;
using Sidecar.Core.Reference;

namespace Sidecar.Core.Tests.Reference;

public sealed class ReferenceFilesTests : IDisposable
{
    /// <summary>Deletes for real, and can be made to fail.</summary>
    private sealed class FakeBin : IRecycleBin
    {
        public bool Fails { get; set; }
        public List<string> Deleted { get; } = [];
        public void Delete(string path)
        {
            if (Fails) throw new IOException("in use");
            Deleted.Add(Path.GetFileName(path));
            File.Delete(path);
        }
        public void DeleteFolder(string path) => Directory.Delete(path, true);
    }

    private static readonly DateOnly Day = new(2026, 12, 18);
    private readonly TempDir dir = new();
    private readonly FakeBin bin = new();
    private ReferenceFiles Files => new(dir.Path, bin);
    private string Index { get => File.ReadAllText(dir.Combine("reference.yaml")); set => File.WriteAllText(dir.Combine("reference.yaml"), value); }
    public void Dispose() => dir.Dispose();

    private void Put(string name, string text = "x")
    {
        Directory.CreateDirectory(dir.Combine("reference"));
        File.WriteAllText(dir.Combine("reference", name), text);
    }

    private ReferenceItem Item(string name) => Files.Load().Items.Single(i => i.Name == name);
    private FileCard FileItem(string name) => Assert.IsType<FileCard>(Item(name));

    [Fact]
    public void A_game_without_reference_material_has_none_and_no_problems()
    {
        var all = Files.Load();
        Assert.Empty(all.Items);
        Assert.Empty(all.Problems);
        Assert.False(Directory.Exists(dir.Combine("reference")));
    }

    [Fact]
    public void Adding_writes_the_file_and_the_index_and_undo_takes_both_back()
    {
        var (file, done) = Files.AddFile("Dire Marsh: all exits", "Maps", ".png", [1, 2], "https://x.example/a", Day);
        Assert.Equal("Dire Marsh_ all exits.png", file);
        Assert.Equal("items:\n  - title: 'Dire Marsh: all exits'\n    group: Maps\n    file: Dire Marsh_ all exits.png\n    source: https://x.example/a\n    added: 2026-12-18\n", Index);
        Assert.Equal(ReferenceKind.Picture, Assert.Single(Files.Load().Items).Kind);

        Files.Undo(done);
        Assert.Empty(Files.Load().Items);
        Assert.Equal(["reference.yaml", file], bin.Deleted);
    }

    [Theory]
    [InlineData("CON", "_CON.md")]
    [InlineData("地図", "地図.md")]
    [InlineData("A.", "A.md")]
    public void File_names_follow_the_title_in_any_alphabet(string title, string file) => Assert.Equal(file, Files.AddFile(title, null, ".md", [1], null, Day).File);

    [Fact]
    public void A_taken_file_name_gets_a_number_also_when_its_file_is_missing()
    {
        Index = "items:\n  - file: Map.png\n";
        Assert.Equal("Map 2.png", Files.AddFile("Map", null, ".png", [1], null, Day).File);
    }

    [Fact]
    public void One_page_can_be_added_twice()
    {
        Files.AddPage("Drops", "Loot", "https://x.example/guide", Day);
        Files.AddPage("Bosses", null, "https://x.example/guide", Day);
        Assert.Equal(["Bosses", "Drops"], Files.Load().Items.Select(i => i.Name));
    }

    [Fact]
    public void Items_come_latest_first_then_undated_then_files_that_are_not_in_the_index()
    {
        foreach (var f in new[] { "b.md", "a.md", "z.md", "desktop.tmp", "~$z.csv", ".hidden" }) Put(f);
        Index = "items:\n  - title: none\n    url: https://x.example\n  - title: old\n    url: https://x.example\n    added: 2026-01-01\n  - title: new\n    url: https://x.example\n    added: 2026-02-01\n  - title: newer\n    file: Z.md\n    added: 2026-02-01\n";
        Assert.Equal(["newer", "new", "old", "none", "a", "b"], Files.Load().Items.Select(i => i.Name));
        Assert.False(FileItem("a").IsListed);
    }

    [Fact]
    public void One_mistake_is_reported_and_the_rest_loads()
    {
        Index = "items:\n  - title: up\n    file: ..\\notes\\a.md\n  - title: nothing\n  - title: ok\n    url: https://x.example\n    added: soon\n  - file: C:a.md\n";
        var all = Files.Load();
        Assert.Equal("ok", Assert.Single(all.Items).Name);
        Assert.Equal(4, all.Problems.Count);
    }

    [Fact]
    public void A_broken_index_hides_the_files_and_refuses_changes()
    {
        Put("a.md");
        Index = "items: [\n";
        Assert.False(Files.Load().Readable);
        Assert.Empty(Files.Load().Items);
        Assert.Throws<IOException>(() => Files.AddPage("x", null, "https://x.example", Day));
        Assert.Equal("items: [\n", Index);
    }

    [Fact]
    public void A_second_index_left_by_a_sync_conflict_is_reported()
    {
        File.WriteAllText(dir.Combine("reference (conflict).yaml"), "");
        Assert.Contains("reference (conflict).yaml", Assert.Single(Files.Load().Problems));
    }

    [Fact]
    public void Changing_an_item_keeps_fields_and_comments_sidecar_does_not_know()
    {
        Index = "# mine\nitems:\n  - group: Maps   # a\n    title: One\n    url: https://x.example\n    text: kept\n";
        Files.Update(Item("One"), "Two", null, null);
        Assert.Equal("# mine\nitems:\n  - group: \"\"   # a\n    title: Two\n    url: https://x.example\n    text: kept\n".Replace("\"\"", "''"), Index);
        Assert.Empty(Item("Two").Groups);
    }

    [Fact]
    public void An_item_with_several_groups_keeps_them_all()
    {
        Index = "items:\n  - title: One\n    group: [Maps, Keys]\n    url: https://x.example\n";
        Assert.Equal(["Maps", "Keys"], Item("One").Groups);
        Assert.Throws<ArgumentException>(() => Files.Update(Item("One"), "One", "Builds", null));
        Files.Update(Item("One"), "Renamed", null, null);
        Files.RenameGroup("maps", "Areas");
        Assert.Equal(["Areas", "Keys"], Item("Renamed").Groups);
    }

    [Fact]
    public void Renaming_a_group_changes_every_item_in_it()
    {
        Index = "items:\n  - title: One\n    group: maps\n    url: https://x.example\n  - title: Two\n    group: Maps\n    url: https://x.example\n  - title: Three\n    url: https://x.example\n";
        var before = Index;
        var done = Files.RenameGroup("Maps", "Areas");
        Assert.Equal(2, Files.Load().Items.Count(i => i.Groups is ["Areas"]));
        Files.Undo(done);
        Assert.Equal(before, Index);
    }

    [Fact]
    public void A_file_not_in_the_index_gets_an_entry_once_it_is_changed()
    {
        Put("a.md");
        Files.Update(Item("a"), "Guide", "Tactics", null);
        Assert.Equal("items:\n  - title: Guide\n    group: Tactics\n    file: a.md\n", Index);
    }

    [Fact]
    public void Deleting_recycles_the_file_and_undo_brings_back_both_exactly()
    {
        Put("a.csv", "data");
        Index = "items:\n  - title: A   # keep\n    file: a.csv\n    later: 1\n  - title: B\n    url: https://x.example\n";
        var before = Index;
        var done = Files.Delete(Item("A"));
        Assert.Equal(["a.csv"], bin.Deleted);
        Assert.Equal("B", Assert.Single(Files.Load().Items).Name);
        Files.Undo(done);
        Assert.Equal(before, Index);
        Assert.Equal("data", File.ReadAllText(dir.Combine("reference", "a.csv")));
    }

    [Fact]
    public void A_file_that_cannot_be_recycled_stays_in_the_index()
    {
        Put("a.csv");
        Index = "items:\n  - title: A\n    file: a.csv\n";
        var before = Index;
        bin.Fails = true;
        Assert.Throws<IOException>(() => Files.Delete(Item("A")));
        Assert.Equal(before, Index);
    }

    [Fact]
    public void Undo_refuses_once_something_else_changed_the_index()
    {
        var done = Files.AddPage("A", null, "https://x.example", Day);
        Index += "# mine\n";
        Assert.Throws<GameChangedException>(() => Files.Undo(done));
        Assert.Contains("# mine", Index);
    }

    [Fact]
    public void Replacing_with_another_kind_of_file_moves_the_item_to_it()
    {
        Put("a.png");
        Index = "items:\n  - title: A\n    file: a.png\n";
        var done = Files.Replace(Item("A"), ".csv", [1]);
        Assert.Equal("a.csv", FileItem("A").File);
        Assert.False(File.Exists(dir.Combine("reference", "a.png")));
        Files.Undo(done);
        Assert.Equal("a.png", Assert.IsType<FileCard>(Assert.Single(Files.Load().Items)).File);
    }

    [Fact]
    public void A_file_renamed_outside_sidecar_can_be_given_back_to_its_item()
    {
        Put("new name.md");
        Index = "items:\n  - title: Guide\n    group: Tactics\n    file: old.md\n";
        Assert.True(FileItem("Guide").IsMissing);
        Files.Reattach(Item("Guide"), "new name.md");
        var item = Assert.IsType<FileCard>(Assert.Single(Files.Load().Items));
        Assert.Equal(("Guide", "new name.md", false), (item.Name, item.File, item.IsMissing));
    }

    [Fact]
    public void Saving_does_not_overwrite_what_another_program_wrote()
    {
        Put("a.csv", "theirs");
        Assert.Throws<GameChangedException>(() => Files.Save("a.csv", "old"u8.ToArray(), "mine"u8.ToArray()));
        Assert.Equal("theirs", File.ReadAllText(dir.Combine("reference", "a.csv")));
    }

    [Fact]
    public void A_file_another_program_is_writing_to_can_be_read()
    {
        Put("a.csv", "data");
        using var open = new FileStream(dir.Combine("reference", "a.csv"), FileMode.Open, FileAccess.ReadWrite, FileShare.Read);
        Assert.Equal("data"u8.ToArray(), ReferenceFiles.Read(dir.Combine("reference", "a.csv")));
    }

    [Fact]
    public void An_entry_with_a_file_and_an_address_is_a_file_and_an_edit_leaves_the_rest_in_the_index()
    {
        Put("a.md");
        Index = "items:\n  - title: A\n    file: a.md\n    url: https://x.example/a\n    text: kept\n";
        var card = Assert.IsType<FileCard>(Item("A"));
        Files.Update(card, "B", null, null);
        Assert.Equal("items:\n  - title: B\n    file: a.md\n    url: https://x.example/a\n    text: kept\n", Index);
    }

    [Fact]
    public void A_group_is_renamed_even_in_an_entry_that_is_neither_a_file_nor_a_page()
    {
        Index = "items:\n  - title: Broken\n    group: Old\n  - title: P\n    url: https://x.example/p\n    group: Old\n";
        Files.RenameGroup("Old", "New");
        Assert.Equal("items:\n  - title: Broken\n    group: New\n  - title: P\n    url: https://x.example/p\n    group: New\n", Index);
    }
}
