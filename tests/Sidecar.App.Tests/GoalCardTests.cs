using System.Diagnostics;
using Sidecar.App.Services.Dialogs;
using Sidecar.App.Services.Pictures;
using Sidecar.App.ViewModels;
using Sidecar.App.ViewModels.Lists;
using Sidecar.App.ViewModels.Reference;
using Sidecar.Core.Apps;
using Sidecar.Core.Config;
using Sidecar.Core.Notes;
using Sidecar.Core.Reference;
using Sidecar.Core.Search;

namespace Sidecar.App.Tests;

/// <summary>Reference cards with goals, notes and includes, and their places on the Reference screen and in the sidebar.</summary>
public sealed class GoalCardTests : IDisposable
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

    private const string Index = """
        items:
          - title: "Long: night route"
            group: Builds
            url: https://b.example/long
          - title: Boss
            group: Builds
            url: https://b.example/boss
          - title: Keys
            group: Loot
            file: keys.csv
          - title: Ranks
            url: https://b.example/ranks
        """;

    private readonly string folder = Directory.CreateTempSubdirectory("sidecar-cards").FullName;
    private readonly FakeDialogs dialogs = new();
    private readonly FakeDesktop desktop = new();
    private readonly MainViewModel main;
    private ListsViewModel Lists => main.Lists;
    private ReferenceViewModel Reference => main.Reference;
    private string Game => Path.Combine(folder, "games", "one");

    public GoalCardTests()
    {
        Write("game.yaml", "name: One\npages:\n  - title: A\n    url: https://x.example/a\n");
        Write("reference.yaml", Index);
        Write("reference/keys.csv", "Key,Chance\nDock,10%\n");
        var store = new SettingsStore(Path.Combine(folder, "settings.yaml"));
        store.SaveConfigFolder(folder);
        main = TestWindow.Build(store, new AppLauncher(new NoApps()), () => new DateTime(2026, 12, 20), new Bin(), dialogs: dialogs, desktop: desktop, pictures: new PagePictures(Path.Combine(folder, "pictures")));
        main.Reload(selectFolder: "one");
    }

    public void Dispose()
    {
        main.Notes.Dispose();
        Lists.Dispose();
        try { Directory.Delete(folder, true); } catch (IOException) { }
    }

    private void Write(string file, string text)
    {
        var path = Path.Combine([Game, .. file.Split('/')]);
        Directory.CreateDirectory(Path.GetDirectoryName(path)!);
        File.WriteAllText(path, text.Replace("\r\n", "\n"));
    }

    private string Read(string file) => File.ReadAllText(Path.Combine([Game, .. file.Split('/')]));
    private ReferenceCardViewModel Card(string name) => Reference.Cards.Single(c => c.Name == name);

    private async Task Start(string card, string title)
    {
        dialogs.Answers.Enqueue(new StartAnswer(title, "Long", Lists.Playthrough.Lists.FirstOrDefault()?.Definition.File, Lists.Playthrough.Lists.Count == 0 ? "Goals" : null));
        await Card(card).StartCommand.ExecuteAsync(null);
    }

    private GoalRowViewModel Row(string title) => Lists.OpenList!.Goals.Single(e => e.Title == title);

    private void Pinned()
    {
        Write("lists/goals.yaml", "name: Goals\nentries:\n  - title: Boss\n    card: boss\n");
        Write("reference.yaml", Index.Replace("\r\n", "\n").Replace("title: Boss\n", "title: Boss\n    id: boss\n"));
        Write("game.yaml", "name: One\npages:\n  - title: Boss\n    url: https://b.example/boss\n    card: boss\n");
        main.Reload(selectFolder: "one");
        Lists.ShowList("goals");
    }

    [Fact]
    public void A_sidebar_page_added_to_what_is_open_is_its_website_or_its_card()
    {
        main.AddToPanes(main.Pages.Single());
        Assert.True(Reference.IsOpen);
        var page = Reference.Opened()!;
        Assert.Equal("A", page.Name);
        Assert.True(page.IsSidebarPage);
        Assert.Equal("https://x.example/a", page.Address);
        Assert.DoesNotContain(Reference.Cards, c => c.Name == "A");

        Pinned();   // Boss in the sidebar is Reference's card
        main.AddToPanes(main.Pages.Single());
        var boss = Reference.Panes.Panes.Select(p => p.Item).Single(i => i.Name == "Boss");
        Assert.False(boss.IsSidebarPage);
        Assert.True(boss.ShowsSite);
    }

    [Fact]
    public void The_center_shows_a_list_or_the_reference_material_and_goes_home_when_both_close()
    {
        Write("lists/goals.yaml", "name: Goals\nentries:\n  - title: Boss\n");
        Lists.Reload();
        Reference.Open();
        Lists.ShowList("goals");
        Assert.False(Reference.IsOpen);
        Reference.Open();
        Assert.False(Lists.IsListOpen);
        Lists.ShowList("goals");
        Lists.OpenList = null;
        Assert.True(main.ShowsHome);   // no page was open behind the list
    }

    [Fact]
    public void A_card_copies_its_link_and_opens_its_page_or_file_outside_Sidecar()
    {
        Reference.CopyLink(Card("Boss").Item);
        Assert.Equal("https://b.example/boss", Assert.Single(desktop.Copied));
        Reference.OpenInBrowser(Card("Boss").Item);
        Reference.OpenFile(Card("Keys").Item);
        Assert.Equal(["https://b.example/boss", Path.Combine(Game, "reference", "keys.csv")], desktop.Opened.Select(u => u.IsFile ? u.LocalPath : u.AbsoluteUri));
    }

    [Fact]
    public void Opening_a_card_counts_as_playing()
    {
        Write("lists/goals.yaml", "name: Goals\nentries:\n  - title: Boss\n");
        Lists.Reload();
        Assert.Empty(main.Plays.Records);
        Card("Keys").OpenCommand.Execute(null);
        Assert.Equal("one/main", Assert.Single(main.Plays.Records).Key);
    }

    [Fact]
    public async Task Starting_a_card_whose_goal_is_for_later_starts_that_goal()
    {
        Pinned();
        Write("playthroughs/main/progress.yaml", "entries:\n  - list: goals\n    title: Boss\n    place: later\n");
        Lists.Reload();
        await Card("Boss").StartCommand.ExecuteAsync(null);
        Assert.Equal("Boss", Assert.Single(Lists.Playthrough.ActiveGoals).Definition.Title);
    }

    [Fact]
    public async Task A_card_with_a_goal_includes_as_its_goal_with_the_other_goals_on_offer()
    {
        Pinned();
        Write("lists/goals.yaml", "name: Goals\nentries:\n  - title: Boss\n    card: boss\n  - title: Gate\n");
        Lists.Reload();
        dialogs.Answers.Enqueue("Gate");
        await Card("Boss").IncludeCommand.ExecuteAsync(null);
        Assert.Contains("Gate", dialogs.Pickable);
    }

    [Fact]
    public void A_goal_whose_card_is_gone_opens_in_its_list()
    {
        Write("lists/goals.yaml", "name: Goals\nentries:\n  - title: Boss\n    card: gone\n");
        Lists.Reload();
        Lists.OpenGoal(Lists.Playthrough.Goals.Single());
        Assert.True(Row("Boss").IsOpen);
    }

    [Fact]
    public void Only_the_last_change_in_the_window_can_be_undone()
    {
        Write("lists/goals.yaml", "name: Goals\nentries:\n  - title: Boss\n");
        Lists.Reload();
        Card("Ranks").DeleteCommand.Execute(null);
        Assert.Equal(("Deleted \"Ranks\"", true), (main.Notices.Text, main.Notices.OffersUndo));
        Assert.True(Lists.Do(() => Lists.ProgressEditor.SetState(Lists.Playthrough.Lists[0].Definition, "Boss", true)));   // says nothing
        main.Notices.Undo();
        Assert.DoesNotContain("Ranks", Read("reference.yaml"));
        Card("Keys").DeleteCommand.Execute(null);
        main.Notices.Hide();
        main.Notices.Undo();
        Assert.Contains("Keys", Read("reference.yaml"));
        Assert.Equal("Undone: Deleted \"Keys\"", main.Notices.Text);
    }

    [Fact]
    public void A_click_opens_the_thing_itself_whatever_else_there_is_to_a_card()
    {
        Pinned();
        Write("notes/A.md", "[[Boss]]");
        Lists.Reload();
        Card("Boss").OpenCommand.Execute(null);
        Assert.Equal("https://b.example/boss", main.SelectedPage!.Current.AbsoluteUri);
        Assert.Null(Reference.Opened());
        Card("Boss").OpenOwnPageCommand.Execute(null);
        Assert.Equal("Boss", Reference.Opened()!.Goal!.Title);
        Reference.CloseItem();   // with something open, a click adds to it instead
        Card("Keys").OpenCommand.Execute(null);
        Assert.NotNull(Reference.Opened()!.Table);
    }

    [Fact]
    public void A_card_found_by_its_notes_opens_where_they_are()
    {
        Write("reference.yaml", Index.Replace("\r\n", "\n").Replace("title: Boss\n", "title: Boss\n    notes: Bring a lantern\n"));
        Lists.Reload();
        Reference.OpenFound("Boss", "https://b.example/boss", inside: true);
        Assert.Equal("Bring a lantern", Reference.Opened()!.Notes);
        Reference.OpenFound("Boss", "https://b.example/boss", inside: false);
        Assert.Equal("https://b.example/boss", main.SelectedPage!.Current.AbsoluteUri);
        Assert.False(Reference.IsOpen);   // the page is in the center; the card's page waits behind it
    }

    [Fact]
    public async Task A_new_address_given_on_a_goal_and_its_undo_reach_the_sidebar()
    {
        Pinned();
        dialogs.Answers.Enqueue("https://b.example/boss-2");
        await Row("Boss").EditCardPageCommand.ExecuteAsync(null);
        Assert.Contains("url: https://b.example/boss-2", Read("game.yaml"));
        Assert.Equal("https://b.example/boss-2", main.Pages.Single().Url.AbsoluteUri);
        Lists.UndoCommand.Execute(null);
        Assert.Equal("https://b.example/boss", main.Pages.Single().Url.AbsoluteUri);
    }

    [Fact]
    public async Task With_two_cards_alike_the_one_of_the_goal_is_changed()
    {
        Write("lists/goals.yaml", "name: Goals\nentries:\n  - title: Boss\n    card: boss\n");
        Write("reference.yaml", "items:\n  - title: Boss\n    id: boss\n    url: https://b.example/boss\n  - title: Boss\n    url: https://b.example/boss\n    notes: second\n");
        Lists.Reload(); Lists.ShowList("goals");
        dialogs.Answers.Enqueue("https://b.example/boss-2");
        await Row("Boss").EditCardPageCommand.ExecuteAsync(null);
        Assert.Equal("https://b.example/boss-2", Assert.IsType<WebPageCard>(Lists.CardWith("boss")).Url);
    }

    [Fact]
    public async Task A_card_without_a_title_gets_none_with_its_new_address()
    {
        Write("lists/goals.yaml", "name: Goals\nentries:\n  - title: Boss\n    card: boss\n");
        Write("reference.yaml", "items:\n  - url: https://b.example/boss\n    id: boss\n");
        Lists.Reload(); Lists.ShowList("goals");
        dialogs.Answers.Enqueue("https://c.example/boss");
        await Row("Boss").EditCardPageCommand.ExecuteAsync(null);
        Assert.DoesNotContain("title", Read("reference.yaml"));
    }

    [Fact]
    public async Task The_address_of_a_web_page_card_can_be_changed_from_the_card_and_from_its_goal()
    {
        dialogs.Answers.Enqueue(new ReferenceAnswer(0, "Boss", "Builds", null) { Url = "https://b.example/boss-2" });
        await Reference.Cards.Single(c => c.Name == "Boss").EditCommand.ExecuteAsync(null);
        Assert.Equal("https://b.example/boss", dialogs.Reference!.Url);
        Assert.Equal("https://b.example/boss-2", Reference.Cards.Single(c => c.Name == "Boss").Address);
        Reference.UndoCommand.Execute(null);
        Assert.Equal("https://b.example/boss", Reference.Cards.Single(c => c.Name == "Boss").Address);

        Write("lists/goals.yaml", "name: Goals\nentries:\n  - title: Boss\n    card: boss\n");
        Write("reference.yaml", Index.Replace("title: Boss\n", "title: Boss\n    id: boss\n").Replace("title: Boss\r\n", "title: Boss\r\n    id: boss\r\n"));
        Lists.Reload();
        Lists.ShowList("goals");
        var row = Lists.OpenList!.Goals.Single();
        Assert.True(row.HasCardPage);
        dialogs.Answers.Enqueue("https://b.example/boss-3");
        await row.EditCardPageCommand.ExecuteAsync(null);
        Assert.Equal("https://b.example/boss-3", Reference.Cards.Single(c => c.Name == "Boss").Address);
        Assert.Equal("Builds", Reference.Cards.Single(c => c.Name == "Boss").Item.Groups.Single());
        Assert.Equal("https://b.example/boss-3", Lists.GoalLinks(Lists.Playthrough.Lists.Single().Definition.Goals[0])[0].Url);
        Assert.True(LinkChipViewModel.For(Lists.GoalLinks(Lists.Playthrough.Lists.Single().Definition.Goals[0]), "", Lists)[0].CanEdit);
    }

    [Fact]
    public async Task A_web_page_is_added_to_reference_by_typing_its_address()
    {
        dialogs.Answers.Enqueue("not one");
        await Reference.AddAddressCommand.ExecuteAsync(null);
        Assert.Contains("http://", main.StatusMessage);
        dialogs.Answers.Enqueue("https://b.example/typed");
        dialogs.Answers.Enqueue(new ReferenceAnswer(0, "Typed", null, null));
        await Reference.AddAddressCommand.ExecuteAsync(null);
        Assert.Equal("https://b.example/typed", Reference.Cards.Single(c => c.Name == "Typed").Address);
    }

    [Fact]
    public async Task A_card_shows_its_goal_on_its_own_page()
    {
        Card("Boss").OpenCommand.Execute(null);
        Assert.Equal("https://b.example/boss", main.SelectedPage!.Url.AbsoluteUri);
        Assert.False(Reference.IsOpen);

        await Start("Long: night route", "Long run");
        Assert.Equal("Long", dialogs.Starting!.Lookup);
        Assert.Equal("Long run", Lists.Playthrough.ActiveGoals.Single().Definition.Title);
        Card("Long: night route").OpenOwnPageCommand.Execute(null);
        Assert.True(Reference.IsOpen);
        Assert.Equal("Long run", Reference.Opened()!.Goal!.Title);
        Assert.Equal("Builds · working on it in Goals", Reference.Opened()!.Standing);
        Reference.Opened()!.OpenWebPageCommand.Execute(null);
        Assert.True(main.ShowsPage);
    }

    [Fact]
    public async Task Ticking_a_need_on_the_card_shows_on_the_card_in_the_collection_and_survives_finishing()
    {
        await Start("Long: night route", "Long");
        Lists.Do(() => Lists.ListEditor.AddNeed(Lists.Playthrough.Lists[0].Definition, "Long", "Aim", null, false));
        Card("Long: night route").OpenOwnPageCommand.Execute(null);
        var page = Reference.Opened()!;
        Assert.False(page.CanFinish);
        page.Goal!.Needs.Single().ToggleCommand.Execute(null);
        Assert.Same(page, Reference.Opened());   // what's open stays open while everything is read again
        Assert.True(page.CanFinish);
        Assert.Equal("Working on it · 1 of 1", Card("Long: night route").Detail);
        page.FinishCommand.Execute(null);
        Assert.Equal(("Finished", true, 1d), (Card("Long: night route").Detail, Card("Long: night route").IsFinished, Card("Long: night route").Share));
    }

    [Fact]
    public async Task A_goal_is_connected_to_a_card_from_its_list()
    {
        Write("lists/farm.yaml", "entries:\n  - title: My boss\n    links: [\"https://b.example/boss\"]\n  - title: Ranks\n  - title: Other\n");
        Lists.Reload();
        Lists.ShowList("farm");
        GoalRowViewModel Row(string title) => Lists.OpenList!.Goals.Single(e => e.Title == title);
        Assert.Equal((true, false), (Row("My boss").CanConnect, Row("My boss").HasCardPage));
        dialogs.Answers.Enqueue("Boss");
        await Row("My boss").ConnectCommand.ExecuteAsync(null);
        Assert.Equal(["Boss", "Keys", "Long: night route", "Ranks"], dialogs.Pickable);   // the one that looks the same comes first
        Assert.Equal((false, true), (Row("My boss").CanConnect, Row("My boss").HasCardPage));
        Assert.Equal("My boss", Lists.Playthrough.FindCard(Card("Boss").Item.Id)!.Goal!.Definition.Title);
        dialogs.Answers.Enqueue(null);
        await Row("Ranks").ConnectCommand.ExecuteAsync(null);
        Assert.Equal(["Ranks", "Keys", "Long: night route"], dialogs.Pickable);   // one that has a goal isn't there
        Assert.True(Row("Ranks").CanConnect);
        Reference.UndoCommand.Execute(null);
    }

    [Fact]
    public async Task A_goal_that_looks_the_same_is_offered_to_connect()
    {
        Write("lists/farm.yaml", "entries:\n  - title: My boss\n    links: [\"https://b.example/boss\"]\n    needs:\n      - Key\n  - title: Other\n");
        Lists.Reload();
        dialogs.Answers.Enqueue(0);
        await Card("Boss").StartCommand.ExecuteAsync(null);
        Assert.Equal("Working on it · 0 of 1", Card("Boss").Detail);
        Lists.ShowList("farm");
        var row = Lists.OpenList!.Working.Single(r => r.Title == "My boss");
        Assert.False(row.HasLinks);   // the link is the card already
        // It opens up in place like any other goal, and its card has a button.
        row.ToggleOpenCommand.Execute(null);
        Assert.Equal((true, false), (row.IsOpen, Reference.IsOpen));
        row.ToggleOpenCommand.Execute(null);
        Assert.False(row.IsOpen);
        row.OpenCardCommand.Execute(null);
        Assert.Equal("Boss", Reference.Opened()!.Name);
        Reference.UndoCommand.Execute(null);
        Assert.DoesNotContain("card:", Read("lists/farm.yaml"));
        Assert.False(File.Exists(Path.Combine(Game, "playthroughs", "main", "progress.yaml")));
    }

    [Fact]
    public async Task Cards_include_cards_before_anything_is_started()
    {
        dialogs.Answers.Enqueue("Keys");
        await Card("Boss").IncludeCommand.ExecuteAsync(null);
        Assert.Equal(["Keys", "Long: night route", "Ranks"], dialogs.Pickable);
        Assert.Equal("Includes Keys", Card("Boss").Detail);
        Card("Boss").OpenOwnPageCommand.Execute(null);
        Assert.Equal("Keys", Reference.Opened()!.Includes.Single().Name);
        Reference.Opened()!.Includes.Single().OpenCommand.Execute(null);
        Assert.NotNull(Reference.Opened()!.Table);
    }

    [Fact]
    public void Sections_go_by_group_by_kind_or_not_at_all_and_are_remembered()
    {
        string Shown() => string.Join(" | ", Reference.Sections.Select(s => $"{s.Title}: {string.Join(", ", s.Cards.Select(c => c.Name))}"));
        Assert.Equal("Builds: Boss, Long: night route | Loot: Keys | No group: Ranks", Shown());
        Reference.By = SectionsBy.Kind;
        Assert.Equal(["Web pages", "Tables"], Reference.Sections.Select(s => s.Title).Order().Reverse());
        Assert.Equal("Kind", Reference.SectionsOf["one"]);
        Reference.By = SectionsBy.None;
        Assert.Null(Assert.Single(Reference.Sections).Title);
    }

    [Fact]
    public void A_long_section_shows_its_first_cards_until_it_is_opened_up()
    {
        Write("reference.yaml", "items:\n" + string.Concat(Enumerable.Range(1, 9).Select(i => $"  - title: B{i}\n    group: Builds\n    url: https://b.example/{i}\n")) + "  - title: C\n    group: Maps\n    url: https://b.example/c\n");
        Lists.Reload();
        var builds = Reference.Sections.Single(s => s.Title == "Builds");
        Assert.Equal((6, "Show all 9"), (builds.Cards.Count, builds.ShowAllText));
        builds.ShowAllCommand.Execute(null);
        Assert.Equal((9, "Show fewer"), (builds.Cards.Count, builds.ShowAllText));
        builds.ShowAllCommand.Execute(null);
        Assert.Equal((6, "Show all 9"), (builds.Cards.Count, builds.ShowAllText));
        builds.ShowAllCommand.Execute(null);
        Reference.Filter = "b";   // shows every match, so there's nothing to close
        Assert.Null(Reference.Sections.Single(s => s.Title == "Builds").ShowAllText);
    }

    [Fact]
    public void Anything_can_be_pinned_and_a_table_opens_from_the_sidebar()
    {
        Card("Keys").SwitchPinCommand.Execute(null);
        var pin = main.Pages.Last();
        Assert.True(pin.IsCard);
        main.SelectedPage = pin;
        Assert.Equal("Keys", Reference.Opened()!.Name);
        Assert.False(main.ShowsPage);
        Reference.Close();
        Assert.True(main.ShowsHome);
        main.OpenPage(pin);   // it's still the selected one
        Assert.Equal("Keys", Reference.Opened()!.Name);

        Card("Keys").DeleteCommand.Execute(null);
        Assert.Equal(["A"], main.Pages.Select(p => p.Title));
        Reference.UndoCommand.Execute(null);
        Assert.Equal(["A", "Keys"], main.Pages.Select(p => p.Title));
        Card("Keys").SwitchPinCommand.Execute(null);
        Assert.Equal(["A"], main.Pages.Select(p => p.Title));
        Assert.Contains(Reference.Cards, c => c.Name == "Keys");
    }

    [Fact]
    public void A_page_from_the_sidebar_moves_to_reference()
    {
        Reference.TakeFromSidebar(main.Pages.Single().Config!);
        Assert.Empty(main.Pages);
        Assert.Equal("https://x.example/a", Assert.IsType<WebPageCard>(Card("A").Item).Url);
    }

    [Fact]
    public async Task Highlighted_text_is_kept_and_leads_back_to_its_place()
    {
        PasteChoice Page(string url) => new(ReferenceKind.Page, "", [], url);
        dialogs.Answers.Enqueue(new ReferenceAnswer(0, "Vault", null, null));
        await Reference.Add([Page("https://b.example/vault")], "Vault", highlighted: "Wait for the flare - then run");
        Assert.Equal("Wait for the flare - then run", Card("Vault").Text);
        Card("Vault").OpenOwnPageCommand.Execute(null);
        Assert.Equal("Wait for the flare - then run", Reference.Opened()!.Highlighted);
        Reference.Opened()!.OpenWebPageCommand.Execute(null);
        Assert.Equal("https://b.example/vault#:~:text=Wait%20for%20the%20flare%20-%20then%20run", main.SelectedPage!.Url.AbsoluteUri);

        dialogs.Answers.Enqueue(0);   // to the notes of the card that's there
        await Reference.Add([Page("https://b.example/boss")], "Boss", highlighted: "Shoot the eye");
        Assert.Equal("Shoot the eye", Card("Boss").Item.Notes);
        Assert.Single(SearchIndex.Of([new SearchGame(main.SelectedGame!, "main")]).Find("the eye", _ => true, 9));
    }

    [Fact]
    public void Searching_for_a_card_opens_its_website()
    {
        Write("reference.yaml", Index.Replace("    url: https://b.example/boss", "    url: https://b.example/boss\n    notes: Shoot the eye"));
        Lists.Reload();
        var found = SearchIndex.Of([new SearchGame(main.SelectedGame!, "main")]);
        main.OpenFound(found.Find("boss", _ => true, 1).Single());
        Assert.Equal("https://b.example/boss", main.SelectedPage!.Url.AbsoluteUri);
        Assert.True(main.ShowsPage);
        main.OpenFound(found.Find("the eye", _ => true, 1).Single());   // in its notes, so those show
        Assert.Equal("Boss", Reference.Opened()!.Name);
    }

    [Fact]
    public async Task A_picture_is_wanted_for_a_web_page_card_unless_one_was_chosen_or_none_is_wanted()
    {
        Assert.Null(Reference.PictureWanted("https://b.example/else"));
        Assert.Equal(0, Reference.PictureWanted("https://b.example/boss"));
        Card("Boss").RemovePictureCommand.Execute(null);
        Assert.Null(Reference.PictureWanted("https://b.example/boss"));

        using var image = new SkiaSharp.SKBitmap(20, 10);
        var picked = Path.Combine(folder, "picked.png");
        File.WriteAllBytes(picked, image.Encode(SkiaSharp.SKEncodedImageFormat.Png, 100).ToArray());
        dialogs.Answers.Enqueue(picked);
        await Card("Boss").ChoosePictureCommand.ExecuteAsync(null);
        Assert.Equal("Boss.png", Card("Boss").Item.Picture);
        Assert.True(File.Exists(Path.Combine(Game, "reference", "pictures", "Boss.png")));
        Assert.Null(Reference.PictureWanted("https://b.example/boss"));

        Card("Boss").TakePictureAgainCommand.Execute(null);
        Assert.Null(Card("Boss").Item.Picture);
        Assert.Equal(1, Reference.PictureWanted("https://b.example/boss"));
        Assert.Equal("https://b.example/boss", main.SelectedPage!.Url.AbsoluteUri);
    }

    [Fact]
    public void The_page_that_links_open_in_can_be_closed()
    {
        Card("Boss").OpenCommand.Execute(null);
        Assert.True(main.ShowsClose);
        main.CloseLinkedCommand.Execute(null);
        Assert.Equal(["A"], main.Pages.Select(p => p.Title));
        Assert.True(main.ShowsHome);
    }
}
