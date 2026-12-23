using Sidecar.Core.Lists;
using Sidecar.Core.Lists.Tracking;
using Sidecar.Core.Notes;
using Sidecar.Core.Reference;

namespace Sidecar.Core.Tests.Notes;

public sealed class NoteLinkTests : IDisposable
{
    private sealed class Bin : IRecycleBin
    {
        public void Delete(string path) => File.Delete(path);
        public void DeleteFolder(string path) => Directory.Delete(path, true);
    }

    private readonly TempDir dir = new();
    private string Game => dir.Combine("games", "one");
    private NoteLinkEditor Links => new(Game, "main", new Bin());
    private ListEditor Lists => new(Game, "main", new Bin(), new DateOnly(2026, 12, 19));
    private ProgressEditor Progress => new(Game, "main", new DateOnly(2026, 12, 19));
    private GoalListDefinition List => ListFiles.Lists(Game, "main").Single();

    public NoteLinkTests() => Write("game.yaml", "name: One\n");
    public void Dispose() => dir.Dispose();

    private string PathOf(string file) => Path.Combine([Game, .. file.Split('/')]);
    private string Read(string file) => File.ReadAllText(PathOf(file));
    private void Write(string file, string text)
    {
        Directory.CreateDirectory(Path.GetDirectoryName(PathOf(file))!);
        File.WriteAllText(PathOf(file), text);
    }

    [Fact]
    public void Links_and_headings_are_found_but_not_in_code()
    {
        var note = NoteContents.Of("a.md", "# One ##\r\n- see [[ Gate#People ]] and [[Map|the map]]\r\n`[[No]]` [[Yes]]\r\n```\r\n# no\r\n[[No]]\r\n```\r\n## Two\r\n[[]] [[|x]]");
        Assert.Equal([("Gate#People", 1), ("Map", 1), ("Yes", 2)], note.Links.Select(l => (l.Text, l.Line)));
        Assert.Equal([("One", 0), ("Two", 7)], note.Headings.Select(h => (h.Text, h.Line)));
        Assert.Equal("see Gate#People and the map", note.LineAt(1));
        Assert.Equal(7, note.LineOf("two"));
    }

    [Theory]
    [InlineData("```inline``` first\n[[Gate]]\n# Head", 1, 1)]
    [InlineData("- item\n  ```\n  code\n    ```\n\n[[Gate]]", 1, 0)]
    [InlineData("> ```\n> [[Gate]]\n> # no\n> ```", 0, 0)]
    [InlineData("- item\n\n    ```\n    [[Gate]]\n    ```\n\n    [[Gate]]", 1, 0)]
    [InlineData("text\n\n    [[Gate]]\n\n> ## Quoted [[Gate]]", 1, 1)]
    [InlineData("Title\n===\n`` a [[Gate]] ` `` [[Gate]]", 1, 1)]
    public void Code_is_what_Markdown_says_it_is(string text, int links, int headings)
    {
        foreach (var newline in new[] { "\n", "\r\n" })
        {
            var written = text.Replace("\n", newline);
            var note = NoteContents.Of("a.md", written);
            Assert.Equal((links, headings), (note.Links.Count, note.Headings.Count));
            Assert.All(note.Links, l => Assert.Equal(("Gate", "[["), (written.Substring(l.At, 4), written.Substring(l.At - 2, 2))));
            Assert.All(note.Links, l => Assert.Contains("[[Gate]]", written.Split('\n')[l.Line]));
        }
    }

    [Theory]
    [InlineData("gate", NoteTargetKind.Note, null)]
    [InlineData("Gate#The People", NoteTargetKind.Note, "The People")]
    [InlineData("reference/Gate", NoteTargetKind.Card, null)]
    [InlineData("goals/Gate", NoteTargetKind.Goal, null)]
    [InlineData("Room #3", NoteTargetKind.Note, null)]
    [InlineData("Room #3#North", NoteTargetKind.Note, "North")]
    [InlineData("What: now?", NoteTargetKind.Note, null)]
    [InlineData("Map old", NoteTargetKind.Card, null)]
    public void A_name_means_a_note_then_a_card_then_a_goal(string text, NoteTargetKind kind, string? heading)
    {
        var targets = Targets();
        var match = targets.Resolve(text)!;
        Assert.Equal((kind, heading), (match.Target.Kind, match.Heading));
        Assert.Null(targets.Resolve("Nowhere"));
        // What's written for anything leads back to it.
        Assert.All(targets.All, t => Assert.Equal(t, targets.Resolve(targets.TextFor(t))!.Target));
    }

    private static NoteTargets Targets() => new([
        new(NoteTargetKind.Goal, "Gate", "goals"), new(NoteTargetKind.Card, "Gate", "x"), new(NoteTargetKind.Card, "Map [old]", "y"),
        .. new[] { "Gate", "Room #3", "What_ now_" }.Select(n => NoteTargets.Of(n + ".md"))]);

    [Fact]
    public void Renaming_a_note_renames_the_links_to_it_and_nothing_else()
    {
        Write("notes/Gate.md", "Me: [[Gate#People]]\n");
        Write("notes/Map.md", "[[gate]], [[Gate#People|them]], `[[Gate]]`, [[goals/Gate]], Gate\r\n");
        Write("lists/a.yaml", "entries:\n  - title: Gate\n  - title: Door\n");
        Write("notes/Other.md", "[[Door]]");
        Assert.Equal(PathOf("notes/Door.md"), Links.RenameNote(PathOf("notes/Gate.md"), "Door"));
        Assert.Equal("Me: [[Door#People]]\n", Read("notes/Door.md"));
        Assert.Equal("[[Door]], [[Door#People|them]], `[[Gate]]`, [[goals/Gate]], Gate\r\n", Read("notes/Map.md"));
        Assert.Equal("[[goals/Door]]", Read("notes/Other.md"));   // it meant the goal, and still does
        Assert.False(File.Exists(PathOf("notes/Gate.md")));
    }

    [Fact]
    public void Renaming_a_goal_takes_its_links_along_and_back()
    {
        Write("lists/a.yaml", "entries:\n  - title: Gate\n");
        Write("notes/Map.md", "To [[Gate]]\n");
        var before = Read("lists/a.yaml");
        var done = Links.Rename(NoteTargets.Of(List, List.Goals[0]), () => { Lists.RenameGoal(List, "Gate", "Door"); return "Door"; });
        Assert.Equal("To [[Door]]\n", Read("notes/Map.md"));
        Write("notes/New.md", "[[Door]] too");   // typed since
        Write("notes/Map.md", "To [[Door]] and on\n");
        Links.Undo(done);
        Assert.Equal(("[[Gate]] too", "To [[Gate]] and on\n"), (Read("notes/New.md"), Read("notes/Map.md")));
        Write("notes/Map.md", "To [[Gate]]\n");
        Assert.Equal((before, "To [[Gate]]\n"), (Read("lists/a.yaml"), Read("notes/Map.md")));
    }

    [Fact]
    public void When_one_note_cannot_be_written_nothing_is_renamed()
    {
        Write("notes/Gate.md", "here");
        Write("notes/A.md", "[[Gate]]");
        Write("notes/B.md", "[[Gate]]");
        File.SetAttributes(PathOf("notes/B.md"), FileAttributes.ReadOnly);
        try { Assert.ThrowsAny<Exception>(() => Links.RenameNote(PathOf("notes/Gate.md"), "Door")); }
        finally { File.SetAttributes(PathOf("notes/B.md"), FileAttributes.Normal); }
        Assert.Equal(("here", "[[Gate]]", "[[Gate]]"), (Read("notes/Gate.md"), Read("notes/A.md"), Read("notes/B.md")));
        Assert.Equal(3, Directory.GetFiles(PathOf("notes")).Length);
    }

    [Fact]
    public void Each_note_that_links_to_something_is_there_once_and_itself_is_not()
    {
        var notes = new[] { NoteContents.Of("Gate.md", "[[Gate#x]]"), NoteContents.Of("Map.md", "one\n- by the [[Gate]]\n[[Gate]]") };
        var map = new NoteMap(new NoteTargets([NoteTargets.Of("Gate.md"), NoteTargets.Of("Map.md")]), notes);
        Assert.Equal([new NoteMention("Map.md", 1, "by the Gate")], map.Mentions(NoteTargets.Of("Gate.md")));
        Assert.Empty(map.Mentions(NoteTargets.Of("Map.md")));
    }
}
