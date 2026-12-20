using System.Diagnostics;
using Sidecar.App.Services;
using Sidecar.App.ViewModels;
using Sidecar.Core.Apps;
using Sidecar.Core.Config;
using Sidecar.Core.Notes;

namespace Sidecar.App.Tests;

/// <summary>Links in notes, to other notes, reference cards and goals.</summary>
public sealed class NoteLinksTests : IDisposable
{
    private sealed class NoApps : IProcessHost
    {
        public IEnumerable<RunningProcess> Running() => [];
        public void Start(ProcessStartInfo info) { }
    }

    private sealed class Bin : IRecycleBin
    {
        public void Delete(string path) => File.Delete(path);
        public void DeleteFolder(string path) => Directory.Delete(path, true);
    }

    private readonly string folder = Directory.CreateTempSubdirectory("sidecar-links").FullName;
    private readonly FakeDialogs dialogs = new();
    private readonly MainViewModel main;
    private readonly List<int> lines = [];
    private NotesViewModel Notes => main.Notes;
    private string Game => Path.Combine(folder, "games", "one");

    public NoteLinksTests()
    {
        Write("game.yaml", "name: One\n");
        Write("notes/Gate.md", "# History\nOld.\n## People\n[[Map of it]] [[Find Bow]]\n");
        Write("notes/World.md", "Top\n\nSee [[Gate#People]]\n[[Nowhere]]\n");
        Write("reference.yaml", "items:\n  - id: bow\n    title: Bow\n    url: https://x.example/bow\n  - title: Map of it\n    url: https://x.example/map\n");
        Write("lists/goals.yaml", "entries:\n  - title: Find Bow\n    card: bow\n  - title: Bow\n");
        var store = new SettingsStore(Path.Combine(folder, "settings.yaml"));
        store.SaveConfigFolder(folder);
        main = new MainViewModel(store, new AppLauncher(new NoApps()), () => new DateTime(2026, 12, 20), new Bin()) { Dialogs = dialogs };
        main.Reload(selectFolder: "one");
        Notes.LineWanted += lines.Add;
    }

    public void Dispose()
    {
        Notes.Dispose();
        main.Lists.Dispose();
        try { Directory.Delete(folder, true); } catch (IOException) { }
    }

    private void Write(string file, string text)
    {
        var path = Path.Combine([Game, .. file.Split('/')]);
        Directory.CreateDirectory(Path.GetDirectoryName(path)!);
        File.WriteAllText(path, text.Replace("\r\n", "\n"));
    }

    private string Read(string file) => File.ReadAllText(Path.Combine([Game, .. file.Split('/')]));
    private void Show(string note) => Notes.SelectedNote = Notes.Notes.Single(n => n.Title == note);

    [Fact]
    public void A_link_opens_the_note_at_its_heading_and_back_returns_to_the_line()
    {
        Show("World");
        Notes.OnLink("Gate#People", 2);
        Assert.Equal(("Gate", 2, true), (Notes.SelectedNote!.Title, lines.Last(), Notes.CanGoBack));
        Notes.OnLink("#history", 3);
        Assert.Equal(("Gate", 0), (Notes.SelectedNote!.Title, lines.Last()));
        Notes.GoBackCommand.Execute(null);
        Assert.Equal(("World", 2, false), (Notes.SelectedNote!.Title, lines.Last(), Notes.CanGoBack));
    }

    [Fact]
    public void A_link_opens_a_card_or_a_goal()
    {
        Notes.OnLink("Map of it", 0);
        Assert.Equal("Map of it", main.Reference.Opened!.Name);
        Notes.OnLink("goals/Bow", 0);
        Assert.True(main.Lists.OpenList!.Entries.Single(e => e.Title == "Bow").IsOpen);
        Notes.OnLink("Find Bow", 0);   // its card's own page
        Assert.Equal("Bow", main.Reference.Opened!.Name);
        Notes.OnLink("goals/Gone", 0);
        Assert.Contains("no goal called \"Gone\"", main.StatusMessage);
    }

    [Fact]
    public void A_link_to_nothing_offers_to_make_the_note()
    {
        Show("World");
        dialogs.Answers.Enqueue(false);
        Notes.OnLink("Nowhere", 3);
        Assert.Equal("World", Notes.SelectedNote!.Title);
        dialogs.Answers.Enqueue(true);
        Notes.OnLink("Nowhere#Later", 3);
        Assert.Equal(("Nowhere", true), (Notes.SelectedNote!.Title, Notes.CanGoBack));
        Notes.GoBackCommand.Execute(null);
        Assert.Equal("World", Notes.SelectedNote!.Title);
    }

    [Fact]
    public void Notes_cards_and_goals_show_which_notes_link_to_them()
    {
        Show("Gate");
        Assert.Equal([("World", "See Gate#People")], Notes.Mentions.Select(m => (m.Title, m.Line)));
        main.Lists.ShowList("goals");
        var goal = main.Lists.OpenList!.Entries.Single(e => e.Title == "Find Bow");
        Assert.Equal(["Gate"], goal.Mentions.Select(m => m.Title));
        Assert.False(main.Lists.OpenList.Entries.Single(e => e.Title == "Bow").HasMentions);

        // A web page card that a note links to has more to it than its website.
        var map = main.Reference.Cards.Single(c => c.Name == "Map of it");
        Assert.True(map.ShowsSiteButton);
        map.OpenCommand.Execute(null);
        Assert.Equal(["Gate"], main.Reference.Opened!.Mentions.Select(m => m.Title));
        Show("World");
        main.Reference.Opened.Mentions[0].OpenCommand.Execute(null);
        Assert.Equal(("Gate", 3), (Notes.SelectedNote!.Title, lines.Last()));
    }

    [Fact]
    public async Task Renaming_a_goal_or_a_card_renames_the_links_also_in_the_open_note()
    {
        Show("Gate");
        Notes.OnEditorChanged("Typed. [[Find Bow]] [[Map of it]]", 0);   // from before it was loaded: ignored
        var shown = "";
        var load = 0;
        Notes.EditorLoadRequested += (text, _, id) => (shown, load) = (text, id);
        Notes.ResendToEditor();
        Notes.OnEditorChanged("Typed. [[Find Bow]] [[Map of it]]", load);
        main.Lists.ShowList("goals");
        dialogs.Answers.Enqueue("Get Bow");
        await main.Lists.OpenList!.Entries.Single(e => e.Title == "Find Bow").RenameCommand.ExecuteAsync(null);
        Assert.Equal("Typed. [[Get Bow]] [[Map of it]]", Read("notes/Gate.md"));
        Assert.Equal(Read("notes/Gate.md"), shown);
        main.Lists.UndoCommand.Execute(null);
        Assert.Equal("Typed. [[Find Bow]] [[Map of it]]", shown);
        Assert.Contains("title: Find Bow", Read("lists/goals.yaml"));

        dialogs.Answers.Enqueue(new ReferenceAnswer(0, "Chart", null, null) { Url = "https://x.example/map" });
        await main.Reference.Edit(main.Reference.Cards.Single(c => c.Name == "Map of it").Item);
        Assert.Equal("Typed. [[Find Bow]] [[Chart]]", shown);
        main.Reference.UndoCommand.Execute(null);
        Assert.Equal("Typed. [[Find Bow]] [[Map of it]]", shown);
        Assert.Contains("title: Map of it", Read("reference.yaml"));
    }

    [Fact]
    public async Task Renaming_a_note_renames_the_links_to_it()
    {
        Show("Gate");
        dialogs.Answers.Enqueue("Grit Gate");
        await Notes.RenameNoteCommand.ExecuteAsync(null);
        Assert.Equal("Grit Gate", Notes.SelectedNote!.Title);
        Assert.Contains("See [[Grit Gate#People]]", Read("notes/World.md"));
        Show("World");
        main.Notices.Undo();   // the last change, so this and not one before it
        Assert.Contains("See [[Gate#People]]", Read("notes/World.md"));
        Assert.Equal(["Gate", "World"], Notes.Notes.Select(n => n.Title));
        Assert.Equal("World", Notes.SelectedNote!.Title);
    }

    [Fact]
    public async Task A_note_whose_name_starts_like_a_heading_opens()
    {
        Show("Gate");
        dialogs.Answers.Enqueue("#1 Gate");
        await Notes.RenameNoteCommand.ExecuteAsync(null);
        Show("World");
        Notes.OnLink("#1 Gate#People", 2);
        Assert.Equal(("#1 Gate", 2), (Notes.SelectedNote!.Title, lines.Last()));
    }

    [Fact]
    public void Of_two_cards_with_one_name_only_the_one_a_link_means_is_offered()
    {
        Write("reference.yaml", "items:\n  - title: Map\n    url: https://x.example/1\n  - title: Map\n    url: https://x.example/2\n");
        main.Lists.Reload();
        Assert.Single(main.Lists.LinkChoices(), c => c.Name == "Map");
    }

    [Fact]
    public void The_editor_is_told_what_can_be_linked_to()
    {
        // "Find Bow" isn't its card's name, so both are there; the goal "Bow" has a card's name.
        Assert.Contains("""{"name":"Bow","text":"goals/Bow","kind":"goal","headings":null}""", Notes.LinkChoices);
        Assert.Contains("""{"name":"Bow","text":"Bow","kind":"card","headings":null}""", Notes.LinkChoices);
        Assert.Contains("""{"name":"Gate","text":"Gate","kind":"note","headings":["History","People"]}""", Notes.LinkChoices);
    }
}
