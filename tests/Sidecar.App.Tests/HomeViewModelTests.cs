using Sidecar.App.Services.Pictures;
using System.Diagnostics;
using Sidecar.App.ViewModels.Home;
using Sidecar.App.ViewModels.Lists;
using Sidecar.App.ViewModels.Settings;
using Sidecar.App.ViewModels;
using Sidecar.Core.Apps;
using Sidecar.Core.Config;
using Sidecar.Core.Journals;
using Sidecar.Core.Lists.Goals;
using Sidecar.Core.Lists;
using SkiaSharp;
using Sidecar.Core.Notes;

namespace Sidecar.App.Tests;

public sealed class HomeViewModelTests : IDisposable
{
    private sealed class Bin : IRecycleBin
    {
        public void Delete(string path) => File.Delete(path);
        public void DeleteFolder(string path) => Directory.Delete(path, true);
    }

    private sealed class Host : IProcessHost
    {
        public int Starts;
        public IEnumerable<RunningProcess> Running() => [new("on", @"C:\on.exe")];
        public void Start(ProcessStartInfo info) => Starts++;
    }

    private const string Goals = """
        name: Goals
        entries:
          - title: Read up
          - title: Armor
            needs:
              - name: Ore
                amount: 8
              - Plans
          - title: Last area
            links:
              - title: Guide
                url: https://g.example/
            needs:
              - North key
              - name: South key
                links:
                  - title: South map
                    url: https://m.example/south

        """;

    private readonly string folder = Directory.CreateTempSubdirectory("sidecar-home").FullName;
    private readonly FakeDialogs dialogs = new();
    private readonly Host host = new();
    private readonly MainViewModel main;
    private DateTime now = new(2026, 12, 14, 20, 0, 0);   // a Monday
    private HomeViewModel Home => main.Home;
    private ListsViewModel Lists => main.Lists;

    public HomeViewModelTests()
    {
        foreach (var name in new[] { "one", "two" })
            Write(name, "game.yaml", $"name: {name}\npages:\n  - title: Wiki\n    url: https://w.example/start\n  - title: B\n    url: https://b.example/\n" + (name == "one" ? "apps:\n  - name: On\n    path: C:\\on.exe\n  - name: Off\n    path: C:\\off.exe\n" : ""));
        Write("one", "lists/goals.yaml", Goals);
        var store = new SettingsStore(Path.Combine(folder, "settings.yaml"));
        store.SaveConfigFolder(folder);
        main = TestWindow.Build(store, new AppLauncher(host), () => now, new Bin(), new SteamLibrary(null), dialogs: dialogs);
        main.Reload(selectFolder: "one");
    }

    public void Dispose()
    {
        main.Notes.Dispose();
        Lists.Dispose();
        try { Directory.Delete(folder, true); } catch (IOException) { }
    }

    private void Write(string game, string file, string text)
    {
        var path = Path.Combine([folder, "games", game, .. file.Split('/')]);
        Directory.CreateDirectory(Path.GetDirectoryName(path)!);
        File.WriteAllText(path, text);
    }

    private void At(int day, int hour)
    {
        now = new DateTime(2026, 12, day, hour, 0, 0);
        main.GoHome();
    }

    private void SaveBox(JournalBoxViewModel box, string happened, string next = "")
    {
        (box.Happened, box.Next) = (happened, next);
        box.SaveCommand.Execute(null);
    }

    private IReadOnlyList<JournalEntry> Saved => new JournalFile(Path.Combine(folder, "games", "one"), "main").Load().Entries;

    [Fact]
    public void A_game_opens_on_home_without_opening_a_page_and_every_way_back_works()
    {
        Assert.True(main.ShowsHome);
        Assert.Null(main.SelectedPage);
        Assert.False(Home.HasLast);
        Assert.True(Home.ShowsNowBox);
        main.SelectedPage = main.Pages[1];
        Assert.True(main.ShowsPage && main.ShowsPageBar);
        main.GoHomeCommand.Execute(null);
        Assert.Same(main.Pages[1], main.SelectedPage);   // still loaded
        main.ShowPage();
        Assert.True(main.ShowsPage);
        Lists.ShowList("goals");
        main.GoHome();
        Assert.True(main.ShowsHome && !Lists.IsListOpen);
        main.SelectedGame = main.Games[1];
        Assert.True(main.ShowsHome);
        Assert.Null(main.SelectedPage);
        Lists.Open(new ListLink("Link", "https://l.example/"));
        Assert.True(main.ShowsPage);
        main.CloseLinked();
        Assert.True(main.ShowsHome);
    }

    [Fact]
    public void What_was_got_since_the_last_time_is_listed_without_what_the_recap_names()
    {
        main.SelectedPage = main.Pages[0];
        Lists.SetHave(Lists.Playthrough.GetShortfalls().Single(n => n.Name == "Ore"), 3);
        At(18, 19);
        Assert.Contains("got Ore", Home.Recap);
        Assert.False(Home.HasLately);
        Lists.SetHave(Lists.Playthrough.GetShortfalls().Single(n => n.Name == "North key"), 1);
        main.GoHome();
        Assert.Equal("North key", Home.Lately.Single().Name);
    }

    [Fact]
    public void A_new_game_says_what_each_part_is_for_until_most_are_used()
    {
        Assert.True(Home.ShowsParts);
        Assert.Equal((false, false, true, true, true), (Home.NoLists, Home.NoPages, Home.NoReference, Home.NoNotes, Home.NoLookups));
        Write("one", "notes/first.md", "Plans");
        main.Reload(selectFolder: "one");
        Assert.False(Home.ShowsParts);
        Lists.ShowList(Lists.Playthrough.Lists[0].Definition.File);
        Assert.True(Lists.OpenList!.OffersLookups);   // until there's a site, a list says what one does
    }

    [Fact]
    public void Two_goals_of_the_same_name_finished_the_same_day_are_both_listed()
    {
        Write("one", "lists/more.yaml", "name: More\nentries:\n  - title: Read up\n");
        main.Reload(selectFolder: "one");
        main.SelectedPage = main.Pages[0];
        Lists.SetHave(Lists.Playthrough.GetShortfalls().Single(n => n.Name == "Ore"), 3);
        At(18, 19);
        foreach (var list in Lists.Playthrough.Lists) Lists.Finish(list.Definition, "Read up");
        main.GoHome();
        Assert.Equal(["Read up", "Read up"], Home.Lately.Select(r => r.Name));
    }

    [Fact]
    public void Nothing_written_tells_what_is_known_and_the_box_is_about_that_session()
    {
        main.SelectedPage = main.Pages[0];
        main.SelectedPage!.Current = new Uri("https://w.example/boss");
        Lists.SetHave(Lists.Playthrough.GetShortfalls().Single(n => n.Name == "Ore"), 3);
        Lists.Finish(Lists.Playthrough.Lists[0].Definition, "Read up");

        At(18, 19);
        Assert.Equal("Last played Monday, 4 days ago", Home.Played);
        Assert.Equal("You finished Read up, got Ore, and had Wiki open.", Home.Recap);
        Assert.False(Home.HasLately);   // it would say the same again
        Assert.True(Home.ShowsLastBox && !Home.ShowsNowBox);
        main.OpenPage(main.Pages[1]);   // starts Friday's session
        main.GoHome();
        Assert.Equal("Last played Monday, 4 days ago", Home.Played);
        Assert.True(Home.ShowsLastBox && Home.ShowsNowBox);

        SaveBox(Home.LastBox, "Beat the boss", "Go north");
        Assert.Equal(new JournalEntry(new DateOnly(2026, 12, 14), "Beat the boss", "Go north"), Assert.Single(Saved));
        Assert.Equal("Beat the boss", Home.Latest!.Happened);
        Assert.False(Home.ShowsLastBox);
        Assert.Null(Home.LastBox.Draft);

        Home.OpenLastPageCommand.Execute(null);
        Assert.Same(main.Pages[0], main.SelectedPage);
        Assert.Equal("https://w.example/boss", main.SelectedPage!.Current.AbsoluteUri);
    }

    [Fact]
    public void Writing_when_stopping_covers_the_session_also_past_midnight()
    {
        At(14, 23);
        main.SelectedPage = main.Pages[0];
        At(15, 1);
        SaveBox(Home.NowBox, "Late one");
        Assert.Equal(new DateOnly(2026, 12, 14), Saved[0].Date);
        At(15, 20);
        Assert.Equal("Late one", Home.Latest!.Happened);
        main.ShowPage();
        At(16, 20);                      // the evening of the 15th has nothing written
        Assert.Null(Home.Latest);
        Assert.Equal("You had Wiki open.", Home.Recap);
        Assert.Equal("Late one", Home.Earlier.Single().Happened);
    }

    [Fact]
    public void Writing_without_opening_anything_counts_as_playing()
    {
        SaveBox(Home.NowBox, "Only wrote");
        main.SelectedPage = main.Pages[0];   // the same evening
        At(16, 20);
        Assert.Equal("Last played Monday, 2 days ago", Home.Played);
        Assert.Equal("Only wrote", Home.Latest!.Happened);
        Assert.False(Home.ShowsLastBox);
    }

    [Fact]
    public void Entries_can_be_changed_and_deleted_with_undo_that_ends_with_the_game()
    {
        SaveBox(Home.NowBox, "One");
        SaveBox(Home.NowBox, "Two", "Then three");
        Assert.Equal(["Two", "One"], Saved.Select(e => e.Happened));
        Home.Earlier[0].DeleteCommand.Execute(null);
        Assert.Single(Saved);
        Assert.Equal(("Deleted the entry", true), (main.Notices.Text, main.Notices.OffersUndo));   // said on the window's notice line
        Home.UndoCommand.Execute(null);
        Assert.Equal(["Two", "One"], Saved.Select(e => e.Happened));
        Assert.Null(Home.Notice);

        dialogs.Answers.Enqueue(("Two!", ""));
        Home.Latest!.EditCommand.Execute(null);
        Assert.Equal(("Two!", false), (Home.Latest.Happened, Home.Latest.HasNext));
        main.SelectedGame = main.Games[1];
        Assert.Null(Home.Notice);
        Home.UndoCommand.Execute(null);
        Assert.Equal("Two!", Saved[0].Happened);
        Assert.Null(main.StatusMessage);
    }

    [Fact]
    public void What_is_typed_is_kept_per_game_until_saved_and_moves_to_last_time()
    {
        main.SelectedPage = main.Pages[0];
        main.GoHome();
        Home.NowBox.Happened = "Half a tho";
        main.SelectedGame = main.Games[1];
        Assert.Equal("", Home.NowBox.Happened);
        main.SelectedGame = main.Games[0];
        Assert.Equal("Half a tho", Home.NowBox.Happened);
        At(16, 20);
        Assert.Equal(("Half a tho", ""), (Home.LastBox.Happened, Home.NowBox.Happened));
        Assert.Equal("Half a tho", main.Plays.Records["one/main"].LastDraft!.Happened);
    }

    [Fact]
    public void The_closest_goal_is_opened_up_and_the_others_follow()
    {
        Write("one", "notes/Routes.md", "x");
        main.Reload(selectFolder: "one", launchAutostart: false);
        Lists.SetHave(Lists.Playthrough.GetShortfalls().Single(n => n.Name == "Ore"), 6);
        Lists.SetHave(Lists.Playthrough.GetShortfalls().Single(n => n.Name == "North key"), 1);
        main.GoHome();
        var top = Home.Top!;
        Assert.Equal(("Last area", "1 to go", "1/2", false), (top.Title, top.Detail, top.RingText, top.CanFinish));
        Assert.Equal([("North key", true), ("South key", false)], top.Needs.Select(n => (n.Name, n.Met)));
        Assert.Equal(["Guide", "South map"], top.Links.Concat(top.Needs[1].Links).Select(l => l.Name));
        Assert.Equal([("Armor", "0 of 2 · Needs 2 Ore and Plans"), ("Read up", "Something to do")], Home.Goals.Select(g => (g.Title, g.Detail)));
        Assert.Equal("Routes", Home.LatestNote);

        // Ticking keeps it in view, also when that puts it behind another goal.
        top.Needs[0].ToggleCommand.Execute(null);
        Assert.Same(top, Home.Top);
        main.GoHome();
        Assert.Equal("Armor", Home.Top!.Title);
        Assert.Equal("6 / 8", Home.Top.Needs[0].CountText);
        Home.Top.Needs[0].AddOneCommand.Execute(null);
        Assert.Equal("7 / 8", Home.Top.Needs[0].CountText);
        Home.Top.Needs[0].ToggleCommand.Execute(null);
        Home.Top.Needs[1].ToggleCommand.Execute(null);
        Assert.True(Home.Top.CanFinish);
        Home.Top.FinishCommand.Execute(null);
        Assert.Equal("Last area", Home.Top!.Title);
        Home.Top.OpenCommand.Execute(null);
        Assert.True(Lists.OpenList!.Goals.Single(e => e.Title == "Last area").IsOpen);
        Assert.False(main.ShowsHome);
    }

    [Fact]
    public void Reading_again_keeps_the_rows_so_a_click_is_not_lost()
    {
        SaveBox(Home.NowBox, "One with @Mira");
        SaveBox(Home.NowBox, "Two");
        Home.People[0].ToggleCommand.Execute(null);
        object[] Rows() => [Home.Latest!, Home.Top!, .. Home.Top!.Needs, .. Home.Top.Links, .. Home.Goals, .. Home.Earlier, .. Home.People, .. Home.PersonLines];
        var before = Rows();
        Lists.Reload();
        Assert.True(before.SequenceEqual(Rows(), ReferenceEqualityComparer.Instance));
        Lists.SetHave(Lists.Playthrough.GetShortfalls().Single(n => n.Name == "Ore"), 1);
        Assert.Equal("1 / 8", Home.Top!.Needs[0].CountText);
    }

    [Fact]
    public void Text_about_last_time_stays_in_view_and_keeps_its_day()
    {
        main.SelectedPage = main.Pages[0];
        At(16, 20);
        main.ShowPage();
        main.GoHome();
        Home.LastBox.Happened = "About Monday";
        SaveBox(Home.NowBox, "About Wednesday");
        Assert.True(Home.ShowsLastBox);
        At(17, 20);
        main.ShowPage();
        At(18, 20);
        Assert.Equal("Not saved yet, about Monday", Home.LastBoxHeading);
        Home.LastBox.SaveCommand.Execute(null);
        Assert.Equal(new DateOnly(2026, 12, 14), Saved.Single(e => e.Happened == "About Monday").Date);
        Assert.Equal("Anything to add about last time?", Home.LastBoxHeading);   // Thursday's is still open
    }

    [Fact]
    public void Text_stays_in_view_when_the_journal_is_missing_for_a_moment()
    {
        SaveBox(Home.NowBox, "One");
        At(16, 20);
        Home.NowBox.Happened = "Typed";
        var folderNow = Path.Combine(folder, "games", "one", "playthroughs");
        Directory.Move(folderNow, folderNow + "x");
        Home.Refresh();
        Directory.Move(folderNow + "x", folderNow);
        Home.Refresh();
        Assert.True(Home.ShowsNowBox);
        Assert.Equal("Typed", Home.NowBox.Happened);
    }

    [Fact]
    public void Writing_in_a_second_session_of_the_day_covers_the_first()
    {
        At(14, 9);
        main.SelectedPage = main.Pages[0];
        At(14, 18);
        main.ShowPage();
        main.GoHome();
        Assert.True(Home.ShowsLastBox);
        SaveBox(Home.NowBox, "Evening");
        Assert.Equal(("Evening", false), (Home.Latest?.Happened, Home.ShowsLastBox));
    }

    [Fact]
    public void Undoing_a_save_gives_the_text_back_and_the_session_counts_as_unwritten()
    {
        At(14, 9);
        SaveBox(Home.NowBox, "Morning");
        At(14, 18);
        main.SelectedPage = main.Pages[0];
        main.GoHome();
        SaveBox(Home.NowBox, "Long text", "Plan");
        Home.NowBox.Happened = "More";
        Home.UndoCommand.Execute(null);
        Assert.Equal(("Long text\nMore", "Plan"), (Home.NowBox.Happened, Home.NowBox.Next));
        Assert.Equal("Morning", Assert.Single(Saved).Happened);
        At(16, 9);
        Assert.Equal("Long text\nMore", Home.LastBox.Happened);
        Assert.NotNull(Home.Recap);
    }

    [Fact]
    public void A_rewrite_that_cannot_be_saved_is_offered_again()
    {
        SaveBox(Home.NowBox, "One");
        dialogs.Answers.Enqueue(("A long rewrite", ""));
        dialogs.Answers.Enqueue(null!);
        using (File.Open(Path.Combine(folder, "games", "one", "playthroughs", "main", "journal.yaml"), FileMode.Open, FileAccess.Read, FileShare.Read))
            Home.Latest!.EditCommand.Execute(null);
        Assert.Equal(["One", "A long rewrite"], dialogs.Journal.Select(j => j.Happened));
        Assert.NotNull(dialogs.Journal[1].Problem);
    }

    [Theory]
    [InlineData("https://www.w.example/boss", "Wiki")]
    [InlineData("https://w.example/boss", "Wiki 2")]
    [InlineData("https://w.example/start#loc=5", "Wiki")]
    public void The_last_page_opens_where_it_was_in_its_own_page(string address, string titleNow)
    {
        main.SelectedPage = main.Pages[0];
        main.SelectedPage!.Current = new Uri(address);
        Write("one", "game.yaml", $"name: one\npages:\n  - title: {titleNow}\n    url: https://w.example/start\n");
        main.Reload("one", false);
        main.SelectedGame = main.Games[1];
        main.SelectedGame = main.Games[0];
        At(16, 20);
        Home.OpenLastPageCommand.Execute(null);
        Assert.Same(main.Pages[0], main.SelectedPage);
        Assert.Equal(address, main.SelectedPage!.Current.AbsoluteUri);
    }

    [Fact]
    public void A_link_to_another_place_on_the_same_page_goes_there()
    {
        Lists.Open(new ListLink("a", "https://l.example/p#a"));
        var went = new List<string>();
        main.SelectedPage!.Going += u => went.Add(u.AbsoluteUri);
        Lists.Open(new ListLink("b", "https://l.example/p#b"));
        Assert.Equal(["https://l.example/p#b"], went);
    }

    [Fact]
    public void The_page_comes_into_view_after_it_is_selected_and_losing_it_goes_home()
    {
        var known = main.SelectedPage;
        PageViewModel? shown = null;
        main.PropertyChanged += (_, e) =>
        {
            if (e.PropertyName == nameof(main.SelectedPage)) known = main.SelectedPage;
            if (e.PropertyName == nameof(main.ShowsPage) && main.ShowsPage) shown ??= known;
        };
        main.SelectedPage = main.Pages[1];
        Assert.Same(main.Pages[1], shown);
        main.SelectedPage = null;
        Assert.True(main.ShowsHome);
    }

    [Fact]
    public void A_new_playthrough_does_not_take_over_a_deleted_ones_past()
    {
        var game = Path.Combine(folder, "games", "one");
        var hard = new PlaythroughEditor(game).Create("Hard", "main", false);
        main.Plays.RecordUse($"one/{hard}", "Wiki", "https://w.example/");
        main.Plays.RecordUse("one/main");
        main.Plays.RecordUse("two/main");
        Directory.Delete(Path.Combine(game, "playthroughs", hard), true);
        Directory.Delete(Path.Combine(folder, "games", "two"), true);
        main.FollowSettings(new SettingsViewModel(main.SettingsStore, "one", dialogs, dialogs, dialogs), "another folder");
        Assert.Equal(3, main.Plays.Records.Count);
        main.FollowSettings(new SettingsViewModel(main.SettingsStore, "one", dialogs, dialogs, dialogs), main.ConfigFolder);
        Assert.Equal("one/main", Assert.Single(main.Plays.Records).Key);
    }

    [Fact]
    public void The_button_opens_the_last_page_or_the_first_one()
    {
        Assert.Equal("Open Wiki", Home.LastPage);
        Home.OpenLastPageCommand.Execute(null);
        Assert.Same(main.Pages[0], main.SelectedPage);
        main.OpenPage(main.Pages[1]);
        main.GoHome();
        Assert.Equal(("Open B", "Last played today"), (Home.LastPage, Home.Played));
    }

    private static byte[] Image(SKEncodedImageFormat format)
    {
        using var image = new SKBitmap(4, 2);
        return image.Encode(format, 90).ToArray();
    }

    [Fact]
    public void A_game_can_have_a_picture_from_anywhere()
    {
        var game = Path.Combine(folder, "games", "one");
        Assert.Null(Home.Picture);
        main.SetPicture(game, () => Image(SKEncodedImageFormat.Png));
        Assert.Equal(Path.Combine(game, "picture.png"), Home.Picture);
        main.SetPicture(game, () => "<svg"u8.ToArray());
        Assert.Contains("isn't a picture", main.StatusMessage);
        Assert.NotNull(Home.Picture);   // the one it had stays
        main.SetPicture(game, () => [0x89, 0x50, 0x4E, 0x47, 1]);   // only looks like one
        Assert.True(new FileInfo(Home.Picture).Length > 5);
        main.SetPicture(game, () => Image(SKEncodedImageFormat.Jpeg));
        Assert.Equal("picture.jpg", Assert.Single(Directory.GetFiles(game, "picture.*").Select(Path.GetFileName)));
        main.SetPicture(game, () => GameIcons.ReadIcon(Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.Windows), "explorer.exe")), GamePicture.Icon);
        Assert.Equal((64, 64), ImageSize.ReadSize(File.ReadAllBytes(Path.Combine(game, "icon.png"))));
        var told = 0;
        void Count(string folder) => told += folder == game ? 1 : 0;
        GameIcons.Changed += Count;
        using (var large = new SKBitmap(1000, 500)) main.SetPicture(game, () => large.Encode(SKEncodedImageFormat.Jpeg, 90).ToArray(), GamePicture.Icon);
        Assert.Equal((64, 32), ImageSize.ReadSize(File.ReadAllBytes(Path.Combine(game, "icon.png"))));
        Assert.Equal(1, told);
        main.Lists.Reload();   // what happens when a file in the game's folder changes
        GameIcons.Changed -= Count;
        Assert.Equal(2, told);
        main.RemovePicture(game);
        Assert.NotNull(GamePicture.Find(game, GamePicture.Icon));   // each is removed by itself
        Assert.Null(Home.Picture);
    }

    [Fact]
    public async Task Start_my_apps_skips_what_is_running()
    {
        await Home.StartAppsCommand.ExecuteAsync(null);
        Assert.Equal(1, host.Starts);
        Assert.Null(main.StatusMessage);
    }

    [Fact]
    public void A_long_time_away_shows_more_of_the_story_and_people_show_their_lines()
    {
        Write("one", "playthroughs/main/journal.yaml", "entries:\n" + string.Concat(Enumerable.Range(1, 12).Select(i => $"  - date: 2026-11-{i:00}\n    happened: 'Day {i}{(i % 5 == 0 ? " with @Mira" : "")}'\n")));
        Lists.Reload();
        Assert.Equal("Last played November 12, 4 weeks ago", Home.Played);   // no record, so the files say
        Assert.Equal("The story so far", Home.EarlierHeading);
        Assert.Equal(8, Home.Earlier.Count);
        Home.ShowAllEarlierCommand.Execute(null);
        Assert.Equal(11, Home.Earlier.Count);
        Assert.False(Home.HasMoreEarlier);
        Home.People.Single().ToggleCommand.Execute(null);
        Assert.Equal(["Day 10 with @Mira", "Day 5 with @Mira"], Home.PersonLines.Select(l => l.Happened));
        Home.People.Single().ToggleCommand.Execute(null);
        Assert.Empty(Home.PersonLines);
    }

    [Fact]
    public void An_unreadable_journal_is_reported_and_cannot_be_written_to()
    {
        Write("one", "playthroughs/main/journal.yaml", "entries: [oops");
        Lists.Reload();
        Assert.Contains("journal.yaml", Home.Problems);
        Assert.False(Home.ShowsNowBox || Home.ShowsLastBox);
    }

    [Fact]
    public void A_list_that_cannot_be_read_is_reported_on_home()
    {
        Write("one", "lists/broken.yaml", "- just\n- a list");
        Lists.Reload();
        Assert.NotNull(Lists.Problem);
        Assert.Equal(Lists.Problem, Home.Problems);
    }

    [Fact]
    public void Sessions_follow_a_renamed_game()
    {
        main.SelectedPage = main.Pages[0];
        main.Plays.FollowRenamedGames(f => f == "one" ? "uno" : f);
        Assert.Equal("uno/main", Assert.Single(main.Plays.Records).Key);
        main.Plays.RecordUse("two/main", "Left by a deleted game", "https://d.example/");
        main.Plays.FollowRenamedGames(f => f == "uno" ? "two" : f);
        Assert.Equal("Wiki", Assert.Single(main.Plays.Records).Value.Current!.PageTitle);
    }
}
