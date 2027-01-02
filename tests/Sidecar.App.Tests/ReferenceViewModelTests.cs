using System.Diagnostics;
using System.Text;
using Autofac;
using CommunityToolkit.Mvvm.Messaging;
using Sidecar.App.Services.Dialogs;
using Sidecar.App.ViewModels;
using Sidecar.App.ViewModels.Messages;
using Sidecar.App.ViewModels.Notes;
using Sidecar.App.ViewModels.Reference;
using Sidecar.Core.Apps;
using Sidecar.Core.Config;
using Sidecar.Core.Lists.Goals;
using Sidecar.Core.Notes;
using Sidecar.Core.Reference;
using Sidecar.Core.Search;

namespace Sidecar.App.Tests;

public sealed class ReferenceViewModelTests : IDisposable
{
    private static readonly byte[] Png = [0x89, 0x50, 0x4E, 0x47, 0x0D, 0x0A, 0x1A, 0x0A, 1, 2, 3];

    private sealed class Bin : IRecycleBin
    {
        public List<string> Deleted { get; } = [];
        public void Delete(string path) { Deleted.Add(File.ReadAllText(path)); File.Delete(path); }
        public void DeleteFolder(string path) => Directory.Delete(path, true);
    }

    private sealed class Host : IProcessHost
    {
        public int Starts;
        public IEnumerable<RunningProcess> Running() => [];
        public void Start(ProcessStartInfo info) => Starts++;
    }

    private const string Index = """
        # mine
        items:
          - title: Ranks
            url: https://x.example/ranks
            added: 2026-12-01
          - title: Keys
            group: Loot
            file: keys.csv
            added: 2026-12-03
          - title: Tips
            group: Tactics
            file: tips.md
            source: https://x.example/tips
            added: 2026-12-02
        """;

    private readonly string folder = Directory.CreateTempSubdirectory("sidecar-reference").FullName;
    private readonly Bin bin = new();
    private readonly FakeDialogs dialogs = new();
    private readonly List<string> reports = [];
    private readonly List<ListLink> opened = [];
    private GamePages pages = new();   // the window's, once a test opens Reference

    public void Dispose() => Directory.Delete(folder, true);

    private string Game(string name) => Path.Combine(folder, "games", name);
    private string FileOf(string name) => Path.Combine(Game("one"), "reference", name);

    private void Write(string index = Index)
    {
        Directory.CreateDirectory(Path.Combine(Game("one"), "reference"));
        File.WriteAllText(Path.Combine(Game("one"), "game.yaml"), "name: One\npages:\n  - title: Wiki\n    url: https://x.example/wiki\n");
        File.WriteAllText(Path.Combine(Game("one"), "reference.yaml"), index);
        File.WriteAllText(FileOf("keys.csv"), "Key,Chance\nDock,10%\nLab,9%\nDire Marsh,2%\n");
        File.WriteAllText(FileOf("tips.md"), "# Tips\n\nWait for the flare.\n");
    }

    private async Task<ReferenceViewModel> Open()
    {
        // The window's parts without the window itself: in its place, links that are opened are kept.
        var window = TestWindow.Open(new SettingsStore(Path.Combine(folder, "settings.yaml")), new AppLauncher(new Host()), () => new DateTime(2026, 12, 18), bin, dialogs: dialogs);
        var status = window.Resolve<StatusLine>();
        status.PropertyChanged += (_, _) => { if (status.Message is { } message) reports.Add(message); };
        window.Resolve<IMessenger>().Register<LinkWanted>(this, (_, m) => opened.Add(m.Link.Link));
        pages = window.Resolve<GamePages>();
        var reference = window.Resolve<ReferenceViewModel>();
        reference.Show(GameLibrary.LoadGame(Game("one")));
        await reference.Reading;
        return reference;
    }

    private static List<string> NamesOf(ReferenceViewModel reference) => reference.Cards.Select(c => c.Name).ToList();
    private static PasteChoice Table(string text) => new(ReferenceKind.Table, ".csv", Encoding.UTF8.GetBytes(text));

    [Fact]
    public async Task The_newest_come_first_and_the_search_box_looks_inside_them()
    {
        Write();
        var reference = await Open();
        Assert.Equal(["Keys", "Tips", "Ranks"], NamesOf(reference));

        reference.Filter = "marsh dire";
        Assert.Equal(["Keys"], NamesOf(reference));
        reference.Filter = "flare";
        Assert.Equal(["Tips"], NamesOf(reference));
        reference.Filter = "nothing like it";
        Assert.True(reference.NoMatches);
    }

    [Fact]
    public async Task Filters_show_only_when_there_is_something_to_tell_apart()
    {
        Write();
        var reference = await Open();
        Assert.Equal(["All", "Loot", "Tactics", "No group"], reference.GroupChips.Select(c => c.Name));
        reference.GroupChips[1].PickCommand.Execute(null);
        Assert.Equal(["Keys"], NamesOf(reference));

        Write("items:\n  - title: Keys\n    file: keys.csv\n");
        File.Delete(FileOf("tips.md"));
        reference.Reload();
        Assert.False(reference.HasChips);
        Assert.Equal(["Keys"], NamesOf(reference));   // the group that was picked is gone
    }

    [Fact]
    public async Task What_is_added_offers_the_page_it_likely_came_from_and_the_last_group()
    {
        Write();
        var reference = await Open();
        pages.Selected = new PageViewModel("Wiki", new Uri("https://x.example/wiki"));
        dialogs.Answers.Enqueue(new ReferenceAnswer(0, "Drops", "Bosses", "https://x.example/wiki"));
        await reference.Add([Table("A,B\n1,2\n")]);
        Assert.Equal("https://x.example/wiki", dialogs.Reference!.Source);
        Assert.Equal("Loot", dialogs.Reference.Group);
        Assert.Equal("Drops", reference.Cards[0].Name);
        Assert.True(File.Exists(FileOf("Drops.csv")));
        Assert.StartsWith("# mine", File.ReadAllText(Path.Combine(Game("one"), "reference.yaml")));

        dialogs.Answers.Enqueue(null);
        await reference.Add([Table("A,B\n1,2\n")]);
        Assert.Equal("Bosses", dialogs.Reference.Group);

        reference.UndoCommand.Execute(null);
        Assert.False(File.Exists(FileOf("Drops.csv")));
        Assert.Equal(["Keys", "Tips", "Ranks"], NamesOf(reference));
    }

    [Fact]
    public async Task A_page_that_is_there_already_says_so_but_can_be_added_again()
    {
        Write();
        var reference = await Open();
        dialogs.Answers.Enqueue(new ReferenceAnswer(0, "Ranks, part two", null, null));
        await reference.Add([new PasteChoice(ReferenceKind.Page, "", [], "https://X.example/ranks")], "Ranks");
        Assert.Contains("already here, as \"Ranks\"", dialogs.Reference!.Note);
        Assert.Equal("Ranks, part two", reference.Cards[0].Name);
    }

    [Fact]
    public async Task Deleting_what_is_open_goes_back_to_the_cards_and_undo_brings_it_back()
    {
        Write();
        var reference = await Open();
        reference.OpenFile("keys.csv", null);
        Assert.NotNull(reference.Opened()!.Table);
        reference.Opened()!.DeleteCommand.Execute(null);
        Assert.Null(reference.Opened());
        Assert.True(reference.IsOpen);
        Assert.False(File.Exists(FileOf("keys.csv")));

        reference.UndoCommand.Execute(null);
        Assert.Equal(3, reference.Cards.Count);
        Assert.Equal(Index, File.ReadAllText(Path.Combine(Game("one"), "reference.yaml")));
    }

    [Fact]
    public async Task A_cell_is_written_when_it_is_left_and_the_table_stays_as_it_was_on_screen()
    {
        Write();
        var reference = await Open();
        reference.OpenFile("keys.csv", null);
        var table = reference.Opened()!.Table!;
        table.SortBy(1);
        Assert.Equal(["Dire Marsh", "Lab", "Dock"], table.Rows.Select(r => r.Cells[0].Typed));
        var row = table.Rows[0];
        row.Cells[1].Typed = "50%";
        Assert.Contains("Dire Marsh,2%", File.ReadAllText(FileOf("keys.csv")));
        row.Cells[1].Commit();
        Assert.Equal("Key,Chance\nDock,10%\nLab,9%\nDire Marsh,50%\n", File.ReadAllText(FileOf("keys.csv")));
        Assert.Same(row, table.Rows[0]);   // it doesn't jump away while it's typed in

        table.SortBy(1);   // the other way
        Assert.Equal("Dire Marsh", table.Rows[0].Cells[0].Typed);
        reference.UndoCommand.Execute(null);
        Assert.Contains("Dire Marsh,2%", File.ReadAllText(FileOf("keys.csv")));
        Assert.Equal("Dock", table.Rows[0].Cells[0].Typed);
    }

    [Fact]
    public async Task A_cell_still_being_typed_in_is_kept_when_the_window_closes_or_another_game_opens()
    {
        Write();
        var reference = await Open();
        reference.OpenFile("keys.csv", null);
        reference.Opened()!.Table!.Rows[0].Cells[0].Typed = "Docks";
        reference.Show(null);
        Assert.Contains("Docks,10%", File.ReadAllText(FileOf("keys.csv")));
        Assert.False(reference.IsOpen);
    }

    [Fact]
    public async Task A_table_changed_elsewhere_is_not_overwritten()
    {
        Write();
        var reference = await Open();
        reference.OpenFile("keys.csv", null);
        File.WriteAllText(FileOf("keys.csv"), "Key,Chance\nOther,1%\n");
        var cell = reference.Opened()!.Table!.Rows[0].Cells[0];
        cell.Typed = "Docks";
        cell.Commit();
        Assert.Equal("Key,Chance\nOther,1%\n", File.ReadAllText(FileOf("keys.csv")));
        Assert.Contains("what you typed wasn't saved: Docks", reports[^1]);
        Assert.Equal("Other", Assert.Single(reference.Opened()!.Table!.Rows).Cells[0].Typed);
    }

    [Fact]
    public async Task What_is_typed_never_lands_in_another_row_when_the_file_changes_meanwhile()
    {
        Write();
        var reference = await Open();
        reference.OpenFile("keys.csv", null);
        var table = reference.Opened()!.Table!;
        var cell = table.Rows[1].Cells[1];
        table.Rows.CollectionChanged += (_, e) => { if (e.Action == System.Collections.Specialized.NotifyCollectionChangedAction.Reset) cell.Commit(); };   // its box loses the focus
        cell.Typed = "typed for Lab";
        const string theirs = "Key,Chance\nNew,0%\nDock,10%\nLab,9%\n";
        File.WriteAllText(FileOf("keys.csv"), theirs);
        reference.Reload();
        Assert.Equal(theirs, File.ReadAllText(FileOf("keys.csv")));
        Assert.Contains("typed for Lab", Assert.Single(reports));
        Assert.Equal(["New", "Dock", "Lab"], table.Rows.Select(r => r.Cells[0].Typed));
    }

    [Fact]
    public async Task A_table_that_cannot_be_written_keeps_what_was_typed_and_closing_saves_a_copy()
    {
        Write();
        var reference = await Open();
        reference.OpenFile("keys.csv", null);
        var cell = reference.Opened()!.Table!.Rows[0].Cells[0];
        using (new FileStream(FileOf("keys.csv"), FileMode.Open, FileAccess.ReadWrite, FileShare.Read))
        {
            cell.Typed = "Docks";
            Assert.False(cell.Commit());
            Assert.Equal("Docks", cell.Typed);
            Assert.Same(cell, reference.Opened()!.Table!.Rows[0].Cells[0]);
            reference.CloseItem();
        }
        Assert.Contains("Dock,10%", File.ReadAllText(FileOf("keys.csv")));
        Assert.Contains("Docks,10%", File.ReadAllText(FileOf("keys (Sidecar copy).csv")));
    }

    [Fact]
    public async Task Replaced_contents_go_to_the_recycle_bin_and_undo_brings_them_back()
    {
        Write();
        var reference = await Open();
        var before = File.ReadAllText(FileOf("keys.csv"));
        reference.Replace(reference.Cards[0].Item, Table("A,B\n1,2\n"));
        Assert.Equal(before, Assert.Single(bin.Deleted));
        reference.UndoCommand.Execute(null);
        Assert.Equal(before, File.ReadAllText(FileOf("keys.csv")));
    }

    [Fact]
    public async Task Typed_text_is_saved_and_neither_version_is_lost_when_the_file_changed_too()
    {
        Write();
        var reference = await Open();
        reference.OpenFile("tips.md", null);
        var item = reference.Opened()!;
        item.EditTextCommand.Execute(null);
        item.TypedText = "# Tips\n\nMine\n";
        item.FinishTextCommand.Execute(null);
        Assert.Equal("# Tips\n\nMine\n", File.ReadAllText(FileOf("tips.md")));
        Assert.True(item.ShowsReading);

        item.EditTextCommand.Execute(null);
        item.TypedText = "Mine again\n";
        File.WriteAllText(FileOf("tips.md"), "Theirs\n");
        reference.Reload();
        Assert.Equal("Theirs\n", item.TypedText);
        Assert.Contains(Directory.GetFiles(Path.Combine(Game("one"), "reference")), f => File.ReadAllText(f) == "Mine again\n");
    }

    [Fact]
    public async Task A_markdown_text_is_read_locked_in_the_editor_and_typed_in_it_after_edit_text()
    {
        Write();
        var reference = await Open();
        reference.OpenFile("tips.md", null);
        var item = reference.Opened()!;
        var loads = new List<(string Text, EditorLoad How, int Id)>();
        item.EditorLoadRequested += (text, how, id) => loads.Add((text, how, id));
        item.ResendToEditor();
        Assert.True(item.ShowsEditor);
        Assert.False(item.ShowsPlainReading);
        Assert.Equal(("# Tips\n\nWait for the flare.\n", EditorLoad.ReadOnly), (loads[^1].Text, loads[^1].How));

        item.OnEditorChanged("Not while reading\n", loads[^1].Id);
        Assert.Null(item.TypedText);
        Assert.Equal("# Tips\n\nWait for the flare.\n", File.ReadAllText(FileOf("tips.md")));

        item.EditTextCommand.Execute(null);
        Assert.Equal(EditorLoad.Focus, loads[^1].How);
        var typing = loads[^1].Id;
        item.OnEditorChanged("# Tips\n\nMine\n", typing);
        item.OnEditorChanged("From an older load\n", typing - 1);
        Assert.Equal("# Tips\n\nMine\n", item.TypedText);
        Assert.Equal(typing, loads[^1].Id);   // what was typed isn't sent back

        File.WriteAllText(FileOf("tips.md"), "Theirs\n");
        reference.Reload();
        Assert.Equal(EditorLoad.KeepPlace, loads[^1].How);
        Assert.Contains(Directory.GetFiles(Path.Combine(Game("one"), "reference")), f => File.ReadAllText(f) == "# Tips\n\nMine\n");

        item.FinishTextCommand.Execute(null);
        Assert.Equal(("Theirs\n", EditorLoad.ReadOnly), (loads[^1].Text, loads[^1].How));
    }

    [Fact]
    public async Task A_picture_pasted_while_typing_is_saved_with_the_card_pictures_and_linked_from_the_text()
    {
        Write();
        var reference = await Open();
        reference.OpenFile("tips.md", null);
        var item = reference.Opened()!;
        var load = 0;
        item.EditorLoadRequested += (_, _, id) => load = id;
        item.ResendToEditor();
        Assert.Equal(Path.Combine(Game("one"), "reference"), item.TextFolder);
        Assert.Null(item.PastePicture(Png, load));   // reading

        item.EditTextCommand.Execute(null);
        Assert.Null(item.PastePicture(Png, load - 1));
        Assert.Equal("![](pictures/2026-12-18-1.png)", item.PastePicture(Png, load));
        Assert.Equal(Png, File.ReadAllBytes(Path.Combine(Game("one"), "reference", "pictures", "2026-12-18-1.png")));
        Assert.Equal(["2026-12-18-1.png"], Directory.GetFiles(Path.Combine(Game("one"), "reference", "pictures")).Select(Path.GetFileName));
    }

    [Fact]
    public async Task A_plain_text_is_read_and_typed_as_it_is()
    {
        Write();
        File.WriteAllText(FileOf("route.txt"), "Left, then *left*\n");
        var reference = await Open();
        reference.OpenFile("route.txt", null);
        var item = reference.Opened()!;
        var loads = 0;
        item.EditorLoadRequested += (_, _, _) => loads++;
        item.ResendToEditor();
        item.EditTextCommand.Execute(null);
        Assert.False(item.ShowsEditor);
        Assert.True(item.ShowsPlainTyping);
        Assert.Equal(0, loads);
    }

    [Fact]
    public async Task A_text_can_be_started_empty_and_opens_for_typing()
    {
        Write();
        var reference = await Open();
        dialogs.Answers.Enqueue(new ReferenceAnswer(0, "Merchants", "Maps", null));
        await reference.AddTextCommand.ExecuteAsync(null);
        Assert.Equal("", dialogs.Reference!.Title);
        Assert.Equal("", File.ReadAllText(FileOf("Merchants.md")));
        var item = reference.Opened()!;
        Assert.Equal("Merchants", item.Name);
        Assert.True(item.IsEditing);
        item.TypedText = "Twin Maiden Husks: Roundtable Hold\n";
        item.FinishTextCommand.Execute(null);
        Assert.Equal("Twin Maiden Husks: Roundtable Hold\n", File.ReadAllText(FileOf("Merchants.md")));
    }

    [Fact]
    public async Task With_an_index_that_cannot_be_read_nothing_shows_and_nothing_changes()
    {
        Write("items: [\n");
        var reference = await Open();
        Assert.False(reference.IsReadable);
        Assert.Empty(reference.Cards);
        Assert.False(reference.IsEmpty);   // nothing was lost, so it doesn't say there's nothing
        Assert.NotNull(reference.Problems);
        dialogs.Answers.Enqueue(new ReferenceAnswer(0, "Drops", null, null));
        await reference.Add([Table("A,B\n1,2\n")]);
        Assert.Equal("items: [\n", File.ReadAllText(Path.Combine(Game("one"), "reference.yaml")));
        Assert.False(File.Exists(FileOf("Drops.csv")));
        Assert.NotEmpty(reports);
    }

    [Fact]
    public async Task A_missing_file_can_be_pointed_at_the_one_it_is_now()
    {
        Write();
        File.Move(FileOf("keys.csv"), FileOf("all keys.csv"));
        var reference = await Open();
        reference.OpenItem(reference.Cards.First(c => c.Name == "Keys").Item);
        Assert.True(reference.Opened()!.IsMissing);
        Assert.Equal(["all keys.csv"], reference.Opened()!.Candidates);
        reference.Opened()!.Reattach("all keys.csv");
        Assert.Equal("Keys", reference.Opened()!.Name);
        Assert.Equal(3, reference.Opened()!.Table!.Rows.Count);
        Assert.Equal(3, reference.Cards.Count);
    }

    [Fact]
    public async Task A_group_is_renamed_for_everything_in_it_and_stays_picked()
    {
        Write();
        var reference = await Open();
        reference.GroupChips[1].PickCommand.Execute(null);
        dialogs.Answers.Enqueue("Treasure");
        await reference.RenameGroupCommand.ExecuteAsync(null);
        Assert.Equal(["Keys"], NamesOf(reference));
        Assert.True(reference.GroupChips.Single(c => c.Name == "Treasure").IsOn);
    }

    [Fact]
    public async Task Search_goes_to_a_row_in_another_game_without_starting_its_apps()
    {
        Write();
        Directory.CreateDirectory(Path.Combine(Game("two"), "notes"));
        File.WriteAllText(Path.Combine(Game("two"), "game.yaml"), "name: Two\n");
        File.WriteAllText(Path.Combine(Game("two"), "notes", "Runs.md"), "a\nb\nthe dire one\n");
        File.AppendAllText(Path.Combine(Game("one"), "game.yaml"), "apps:\n  - name: Map\n    path: C:\\map.exe\n    autostart: true\n");
        var store = new SettingsStore(Path.Combine(folder, "settings.yaml"));
        store.SaveConfigFolder(folder);
        var host = new Host();
        var main = TestWindow.Build(store, new AppLauncher(host), recycleBin: new Bin(), dialogs: dialogs);
        main.Reload(launchAutostart: false, selectFolder: "two");

        var search = main.NewSearch();
        await search.Reading;
        search.Query = "dire";
        Assert.Equal(["Two", "One"], search.Rows.Select(r => r.Heading));
        Assert.Equal(SearchKind.Note, search.Highlighted!.Item.Kind);
        search.MoveHighlight(1);
        Assert.True(search.Open());

        Assert.Equal("One", main.SelectedGame!.DisplayName);
        Assert.Equal(0, host.Starts);
        Assert.True(main.Reference.IsOpen);
        Assert.False(main.ShowsHome || main.ShowsPage);
        Assert.Equal("Dire Marsh", main.Reference.Opened()!.Table!.Selected!.Cells[0].Typed);

        var line = -1;
        main.Notes.LineWanted += l => line = l;
        main.OpenFound(search.Rows[0].Item);
        Assert.Equal("Runs", main.Notes.SelectedNote!.Title);
        Assert.Equal(2, line);

        main.SelectedGame = main.Games.First(g => g.DisplayName == "One");   // picking the game does start them
        for (var tries = 0; host.Starts == 0 && tries < 100; tries++) await Task.Delay(50);   // they start in the background
        Assert.Equal(1, host.Starts);
        main.Notes.Dispose();
        main.Lists.Dispose();
    }

    [Fact]
    public void The_center_shows_one_thing_at_a_time()
    {
        Write();
        var store = new SettingsStore(Path.Combine(folder, "settings.yaml"));
        store.SaveConfigFolder(folder);
        var main = TestWindow.Build(store, new AppLauncher(new Host()), recycleBin: new Bin(), dialogs: dialogs);
        main.Reload(launchAutostart: false, selectFolder: "one");
        (bool Home, bool Page, bool Reference) Shown() => (main.ShowsHome, main.ShowsPage, main.Reference.IsOpen);

        Assert.Equal((true, false, false), Shown());
        main.GoReferenceCommand.Execute(null);
        Assert.Equal((false, false, true), Shown());
        main.OpenPage(main.Pages[0]);
        Assert.Equal((false, true, false), Shown());
        main.GoReferenceCommand.Execute(null);
        main.GoHomeCommand.Execute(null);
        Assert.Equal((true, false, false), Shown());

        main.GoReferenceCommand.Execute(null);
        main.Reference.OpenItem(main.Reference.Cards.First(c => c.Name == "Ranks").Item);   // a page leaves for the center
        Assert.Equal((false, true, false), Shown());
        main.Notes.Dispose();
        main.Lists.Dispose();
    }

    [Fact]
    public async Task Tags_narrow_the_cards_together_with_the_group()
    {
        Write("""
            items:
              - title: A
                group: Builds
                tags: [Bow, Solo]
                url: https://x.example/a
              - title: B
                group: Builds
                tags: Bow # one is enough
                url: https://x.example/b
              - title: C
                tags: [solo]
                url: https://x.example/c
            """);
        var reference = await Open();
        void Pick(string chip) => reference.TagChips.Single(c => c.Name == chip).PickCommand.Execute(null);
        string Chips() => string.Join(",", reference.TagChips.Select(c => $"{c.Name} {c.Count}{(c.IsOn ? "*" : "")}"));
        var solo = reference.TagChips.Last().Name;   // however it's written first
        Assert.Equal($"Bow 2,{solo} 2", Chips());
        Pick("Bow");
        Assert.Equal(["B", "A"], NamesOf(reference));
        Assert.Equal($"Bow 2*,{solo} 1", Chips());
        Pick(solo);
        Assert.Equal(["A"], NamesOf(reference));
        Pick("Bow");
        Assert.Equal(["C", "A"], NamesOf(reference));
        reference.GroupChips.Single(c => c.Name == "Builds").PickCommand.Execute(null);
        Assert.Equal(["A"], NamesOf(reference));
        reference.Filter = "bow";
        Assert.Equal(["A"], NamesOf(reference));
    }

    [Fact]
    public async Task Tags_are_given_changed_and_renamed()
    {
        Write();
        var reference = await Open();
        ReferenceCardViewModel Card(string name) => reference.Cards.Single(c => c.Name == name);
        string Saved() => File.ReadAllText(Path.Combine(Game("one"), "reference.yaml")).Replace("\r\n", "\n");
        var before = Saved();

        dialogs.Answers.Enqueue(new ReferenceAnswer(0, "Keys", "Loot", null) { Tags = ["Early", "Solo"] });
        await Card("Keys").EditCommand.ExecuteAsync(null);
        Assert.Equal(["Early", "Solo"], Card("Keys").Item.Tags);
        Assert.Contains("# mine", Saved());
        dialogs.Answers.Enqueue(new ReferenceAnswer(0, "Keys 2", "Loot", null));   // left as they were
        await Card("Keys").EditCommand.ExecuteAsync(null);
        Assert.Equal(["Early", "Solo"], dialogs.Reference!.Tags);
        Assert.Equal(["Early", "Solo"], Card("Keys 2").Item.Tags);
        reference.UndoCommand.Execute(null);

        await Card("Ranks").TagChoices.Single(t => t.Name == "Solo").PickCommand.ExecuteAsync(null);
        Assert.True(Card("Ranks").TagChoices.Single(t => t.Name == "Solo").IsOn);
        reference.TagChips.Single(c => c.Name == "Solo").PickCommand.Execute(null);
        dialogs.Answers.Enqueue("Alone");
        await reference.RenameTagCommand.ExecuteAsync(null);
        Assert.Equal(["Keys", "Ranks"], NamesOf(reference).Order());
        Assert.Equal(["Early", "Alone"], Card("Keys").Item.Tags);
        await Card("Ranks").TagChoices.Single(t => t.Name == "Alone").PickCommand.ExecuteAsync(null);
        Assert.Equal(["Keys"], NamesOf(reference));
        await Card("Keys").TagChoices.Single(t => t.Name == "Alone").PickCommand.ExecuteAsync(null);
        await Card("Keys").TagChoices.Single(t => t.Name == "Early").PickCommand.ExecuteAsync(null);
        Assert.Equal(before, Saved());   // the last tag takes its line with it
    }

    // ---- panes ----

    private static ReferenceCardViewModel CardOf(ReferenceViewModel reference, string name) => reference.Cards.Single(c => c.Name == name);

    private static List<string> PaneNames(ReferenceViewModel reference) => reference.Panes.Panes.Select(p => p.Item.Name).ToList();

    private async Task<ReferenceViewModel> OpenKeysAndTips()
    {
        Write();
        var reference = await Open();
        CardOf(reference, "Keys").OpenCommand.Execute(null);
        reference.Opened()!.AddAnotherCommand.Execute(null);
        CardOf(reference, "Tips").OpenCommand.Execute(null);
        return reference;
    }

    [Fact]
    public async Task A_card_clicked_while_something_is_open_is_added_as_a_column_on_the_right()
    {
        Write();
        var reference = await Open();
        var keysCard = CardOf(reference, "Keys");
        Assert.False(keysCard.ShowsViewChoices);
        keysCard.OpenCommand.Execute(null);   // nothing open: it opens alone
        Assert.Equal(["Keys"], PaneNames(reference));
        Assert.True(reference.ShowsPanes);
        Assert.False(reference.ShowsCards);

        reference.Opened()!.AddAnotherCommand.Execute(null);   // to all of Reference, with Keys still open
        Assert.True(reference.ShowsCards);
        Assert.False(reference.ShowsPanes);
        Assert.Equal(["Keys"], PaneNames(reference));
        Assert.True(keysCard.ShowsViewChoices);

        CardOf(reference, "Tips").OpenCommand.Execute(null);
        Assert.Equal(["Keys", "Tips"], PaneNames(reference));
        Assert.True(reference.ShowsPanes);
        Assert.True(reference.HasSeveral);
        Assert.Equal("Open (2)", reference.PanesText);

        reference.ShowAllCommand.Execute(null);
        CardOf(reference, "Ranks").OpenCommand.Execute(null);   // a web page card too: its own page, not the website
        keysCard.OpenCommand.Execute(null);   // open already: shown where it is
        Assert.Equal(["Keys", "Tips", "Ranks"], PaneNames(reference));
        Assert.True(reference.ShowsPanes);
        Assert.Empty(opened);

        keysCard.OpenAloneCommand.Execute(null);
        Assert.Equal(["Keys"], PaneNames(reference));
        reference.AddToView(CardOf(reference, "Tips").Item);
        CardOf(reference, "Ranks").OpenAloneCommand.Execute(null);   // a web page card: its own page, not the website
        Assert.Equal(["Ranks"], PaneNames(reference));
        Assert.Empty(opened);
    }

    [Fact]
    public async Task A_web_page_card_beside_others_shows_its_website_and_switches_to_its_notes()
    {
        Write();
        var reference = await Open();

        reference.OpenOwnPage(CardOf(reference, "Ranks").Item);   // asked for its notes page, as from a search inside them
        Assert.False(reference.Opened()!.ShowsSite);
        Assert.True(reference.Opened()!.ShowsNotesPage);

        CardOf(reference, "Keys").OpenAloneCommand.Execute(null);
        reference.AddToView(CardOf(reference, "Ranks").Item);
        var (keys, ranks) = (reference.Panes.Panes[0].Item, reference.Panes.Panes[1].Item);
        Assert.True(ranks.ShowsSite);
        Assert.False(ranks.ShowsNotesPage);
        Assert.Equal("Notes", ranks.SiteSwitchText);
        Assert.False(keys.ShowsSite);   // a table has no website

        ranks.SwitchSiteCommand.Execute(null);
        Assert.False(ranks.ShowsSite);
        Assert.True(ranks.ShowsNotesPage);
        keys.SwitchSiteCommand.Execute(null);
        Assert.False(keys.ShowsSite);

        CardOf(reference, "Ranks").OpenAloneCommand.Execute(null);
        Assert.True(reference.Opened()!.ShowsSite);
    }

    [Fact]
    public async Task A_sidebar_page_joins_what_is_open_for_a_while_without_becoming_reference()
    {
        Write();
        var reference = await Open();

        reference.AddSidebarPage("Raid map", new Uri("https://maps.example/raid"));   // nothing open: it's the one pane
        Assert.Equal(["Raid map"], PaneNames(reference));
        Assert.True(reference.IsOpen);
        var page = reference.Opened()!;
        Assert.True(page.IsSidebarPage);
        Assert.True(page.ShowsSite);
        Assert.False(page.CanSwitchSite);   // it has no notes page
        Assert.Equal("https://maps.example/raid", page.Address);

        reference.AddToView(CardOf(reference, "Keys").Item);
        reference.AddSidebarPage("Raid map", new Uri("https://maps.example/raid"));   // there already
        Assert.Equal(["Raid map", "Keys"], PaneNames(reference));

        File.WriteAllText(Path.Combine(Game("one"), "reference.yaml"), Index.Replace("title: Tips", "title: Flare tips"));
        reference.Reload();   // it isn't one of the cards, and stays
        Assert.Equal(["Raid map", "Keys"], PaneNames(reference));
        Assert.DoesNotContain(reference.Cards, c => c.Name == "Raid map");
        Assert.DoesNotContain("maps.example", File.ReadAllText(Path.Combine(Game("one"), "reference.yaml")));
    }

    [Fact]
    public async Task What_opens_from_elsewhere_takes_the_place_of_one_pane_or_joins_several()
    {
        Write();
        var reference = await Open();

        reference.OpenOwnPage(CardOf(reference, "Keys").Item);
        reference.OpenOwnPage(CardOf(reference, "Tips").Item);   // one open, as browsing does
        Assert.Equal(["Tips"], PaneNames(reference));

        reference.AddToView(CardOf(reference, "Keys").Item);
        reference.OpenOwnPage(CardOf(reference, "Ranks").Item);
        Assert.Equal(["Tips", "Keys", "Ranks"], PaneNames(reference));

        reference.ShowAllCommand.Execute(null);
        reference.OpenOwnPage(CardOf(reference, "Tips").Item);   // open already: nothing moves
        Assert.Equal(["Tips", "Keys", "Ranks"], PaneNames(reference));
        Assert.True(reference.ShowsPanes);
    }

    [Fact]
    public async Task Panes_move_onto_each_others_edges_and_close_on_their_own()
    {
        var reference = await OpenKeysAndTips();
        var (keys, tips) = (reference.Panes.Panes[0].Item, reference.Panes.Panes[1].Item);

        reference.MovePane(tips, keys, PaneEdge.Top);
        var column = Assert.IsType<PaneSplit<ReferenceItemViewModel>>(reference.Panes.Root);
        Assert.Equal(SplitDirection.Rows, column.Direction);
        Assert.Equal(["Tips", "Keys"], PaneNames(reference));

        tips.ClosePaneCommand.Execute(null);
        Assert.Equal(["Keys"], PaneNames(reference));
        Assert.False(reference.HasSeveral);

        keys.BackCommand.Execute(null);   // back to all of it
        Assert.Empty(reference.Panes.Panes);
        Assert.True(reference.ShowsCards);
        Assert.False(reference.HasPanes);
    }

    [Fact]
    public async Task What_is_open_stays_open_while_another_screen_is_in_the_center_until_the_game_changes()
    {
        var reference = await OpenKeysAndTips();
        Directory.CreateDirectory(Game("two"));
        File.WriteAllText(Path.Combine(Game("two"), "game.yaml"), "name: Two\n");

        reference.Close();   // a page, a list or home took the center
        Assert.False(reference.IsOpen);
        reference.Arrive();   // Reference in the sidebar comes back to them
        Assert.True(reference.IsOpen);
        Assert.True(reference.ShowsPanes);
        Assert.Equal(["Keys", "Tips"], PaneNames(reference));
        reference.Arrive();   // and from them to all of it, keeping them
        Assert.True(reference.ShowsCards);
        Assert.Equal(["Keys", "Tips"], PaneNames(reference));

        reference.Show(GameLibrary.LoadGame(Game("two")));
        Assert.Empty(reference.Panes.Panes);
        Assert.False(reference.HasPanes);
    }

    [Fact]
    public async Task A_pane_follows_its_file_and_closes_when_it_is_deleted()
    {
        var reference = await OpenKeysAndTips();

        File.WriteAllText(Path.Combine(Game("one"), "reference.yaml"), Index.Replace("title: Tips", "title: Flare tips"));
        reference.Reload();
        Assert.Equal(["Keys", "Flare tips"], PaneNames(reference));

        reference.Panes.Panes[1].Item.DeleteCommand.Execute(null);
        Assert.Equal(["Keys"], PaneNames(reference));
        Assert.Equal("Keys", reference.Opened()!.Name);
    }
}
