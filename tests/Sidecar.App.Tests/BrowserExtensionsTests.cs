using System.IO.Compression;
using Sidecar.App.Services;
using Sidecar.App.ViewModels;
using Sidecar.App.ViewModels.Settings;
using Sidecar.Core.Config;
using Sidecar.Core.Extensions;
using Sidecar.Core.Sharing;

namespace Sidecar.App.Tests;

public sealed class BrowserExtensionsTests : IDisposable
{
    private const string Blocker = "ddkjiahejlhfcafbddmgiahcphecmpfh";
    private const string Helper = "eimadpbcbfnmbkopoojfekhnkhdbieeh";

    private readonly string root = Path.Combine(Path.GetTempPath(), "sidecar-app-tests", Guid.NewGuid().ToString("N"));
    private readonly SettingsStore settings;
    private readonly ExtensionFolders folders;
    private readonly FakeStore store = new();
    private readonly FakeProfile profile = new();
    private readonly BrowserExtensions extensions;

    public BrowserExtensionsTests()
    {
        settings = new SettingsStore(Path.Combine(root, "settings.yaml"));
        folders = new ExtensionFolders(Path.Combine(root, "Extensions"));
        extensions = new BrowserExtensions(settings, folders, store);
    }

    public void Dispose() { try { Directory.Delete(root, true); } catch (IOException) { } }

    /// <summary>A store package of an extension with this name, version and manifest version, and a button when it has a popup.</summary>
    private static byte[] Package(string name, string version, int manifestVersion = 3, string? popup = null)
    {
        var zip = new MemoryStream();
        var button = popup is null ? "" : $$""", "action": { "default_popup": "{{popup}}", "default_icon": { "16": "i16.png", "48": "i48.png" } }""";
        using (var archive = new ZipArchive(zip, ZipArchiveMode.Create, leaveOpen: true))
        using (var writer = new StreamWriter(archive.CreateEntry("manifest.json").Open()))
            writer.Write($$"""{ "manifest_version": {{manifestVersion}}, "name": "{{name}}", "version": "{{version}}"{{button}} }""");
        var package = new MemoryStream();
        package.Write("Cr24"u8);
        package.Write(BitConverter.GetBytes(3));
        package.Write(BitConverter.GetBytes(0));
        package.Write(zip.ToArray());
        return package.ToArray();
    }

    private sealed class FakeStore : IExtensionStore
    {
        public Dictionary<string, (string Version, byte[] Package)> Offered { get; } = [];
        public List<string> Downloaded { get; } = [];

        public Task<StoreRelease?> FindNewerAsync(string id, string? version) =>
            Task.FromResult(Offered.TryGetValue(id, out var offered) && offered.Version != version ? new StoreRelease(offered.Version, id, null) : null);

        /// <summary>Downloads wait for this when it's set.</summary>
        public TaskCompletionSource? Gate { get; set; }

        public async Task<byte[]> DownloadAsync(StoreRelease release)
        {
            Downloaded.Add(release.Address);
            if (Gate is { } gate) await gate.Task;
            return Offered[release.Address].Package;
        }
    }

    /// <summary>A profile whose ids are the folders' names, as WebView2's come from the folder.</summary>
    private sealed class FakeProfile : IExtensionProfile
    {
        public Dictionary<string, bool> On { get; } = [];
        public List<string> Added { get; } = [];

        public Task<string> AddAsync(string folder)
        {
            if (!File.Exists(Path.Combine(folder, "manifest.json"))) throw new InvalidOperationException("no manifest");
            var id = "id-" + Path.GetFileName(folder);
            Added.Add(id);
            On[id] = true;   // as if adding it again switched it on
            return Task.FromResult(id);
        }

        public Task SetOnAsync(string id, bool on) { On[id] = on; return Task.CompletedTask; }
        public Task RemoveAsync(string id) { On.Remove(id); return Task.CompletedTask; }
    }

    private void Unpacked(string folderName, string name, string version, string? popup = null) =>
        folders.Replace(folderName, f => CrxFile.Unpack(Package(name, version, popup: popup), f));

    [Fact]
    public async Task Each_starts_from_its_folder_and_only_those_for_the_open_game_are_on()
    {
        Unpacked(Blocker, "Blocker", "1");
        Unpacked(Helper, "Helper", "1");
        Unpacked("folder-off", "Off", "1");
        settings.SaveExtensions([
            new() { Name = "Blocker", Store = Blocker, Version = "1" },
            new() { Name = "Helper", Store = Helper, Version = "1", Games = ["destiny-2"] },
            new() { Name = "Off", Folder = "folder-off", Off = true },
        ]);

        await extensions.StartAsync(profile, null);
        Assert.Equal(new Dictionary<string, bool> { ["id-" + Blocker] = true, ["id-" + Helper] = false, ["id-folder-off"] = false }, profile.On);

        await extensions.SwitchToAsync("destiny-2");
        Assert.True(profile.On["id-" + Helper]);
        await extensions.SwitchToAsync("warframe");
        Assert.False(profile.On["id-" + Helper]);
        Assert.Null(extensions.Problem);
    }

    [Fact]
    public async Task A_shared_game_carries_the_store_extensions_on_for_it_and_brings_new_ones_in_for_that_game_only()
    {
        const string Reader = "ghbmnnjooekpmoecnnnilnnbdlolhkhi";
        Unpacked(Blocker, "Blocker", "1");
        Unpacked(Helper, "Helper", "1");
        Unpacked("folder-mine", "Mine", "1");
        settings.SaveExtensions([
            new() { Name = "Blocker", Store = Blocker, Version = "1" },
            new() { Name = "Helper", Store = Helper, Version = "1", Games = ["warframe"] },
            new() { Name = "Mine", Folder = "folder-mine" },
        ]);
        await extensions.StartAsync(profile, null);
        var game = Path.Combine(root, "config", "games", "destiny-2");
        Directory.CreateDirectory(game);
        File.WriteAllText(Path.Combine(game, "game.yaml"), "name: Destiny 2\n");
        var dialogs = new FakeDialogs();
        var sharing = new GameSharing(dialogs, dialogs, dialogs, extensions, () => new DateOnly(2027, 1, 2));
        var file = Path.Combine(root, "Destiny 2.sidecar");
        dialogs.Answers.Enqueue((Func<IReadOnlyList<SharePart>, IReadOnlyList<ShareItem>>)(parts => parts.SelectMany(p => p.Items).ToList()));
        dialogs.Answers.Enqueue(file);

        await sharing.ShareAsync((ReadableGame)GameLibrary.LoadGame(game));

        Assert.Equal(["Blocker"], dialogs.ShareOffered!.Single(p => p.Kind == SharePartKind.Extensions).Items.Select(i => i.Label));   // Helper is Warframe's, Mine isn't from the store

        // As a friend who has the blocker already: the file's list is edited to add one they don't have.
        using (var zip = ZipFile.Open(file, ZipArchiveMode.Update))
        {
            zip.GetEntry("share.yaml")!.Delete();
            using var writer = new StreamWriter(zip.CreateEntry("share.yaml").Open());
            writer.Write($"format: 1\nname: Destiny 2\nparts: [extensions]\nextensions:\n  - id: {Blocker}\n    name: Blocker\n  - id: {Reader}\n    name: Dark Reader\n");
        }
        store.Offered[Reader] = ("4.9", Package("Dark Reader", "4.9"));
        dialogs.Answers.Enqueue(file);
        dialogs.Answers.Enqueue(new Sidecar.App.Services.Dialogs.SharedGameTarget("destiny-2"));
        dialogs.Answers.Enqueue((Func<IReadOnlyList<SharePart>, IReadOnlyList<ShareItem>>)(parts => parts.SelectMany(p => p.Items).Where(i => !i.IsAlreadyHere).ToList()));

        await sharing.AddSharedAsync(Path.Combine(root, "config"), [("destiny-2", "Destiny 2")]);

        Assert.Equal([("Blocker", true), ("Dark Reader", false)], dialogs.ShareOffered!.Single().Items.Select(i => (i.Label, i.IsAlreadyHere)));
        var added = extensions.List.Single(e => e.Store == Reader);
        Assert.Equal(["destiny-2"], added.Games);
        Assert.Equal("Dark Reader is added from the Chrome Web Store.", dialogs.Informed.Last());
    }

    [Fact]
    public async Task A_store_extension_whose_folder_is_gone_is_downloaded_again()
    {
        store.Offered[Blocker] = ("2", Package("Blocker", "2"));
        settings.SaveExtensions([new() { Name = "Blocker", Store = Blocker, Version = "1" }]);

        await extensions.StartAsync(profile, null);

        Assert.Equal([Blocker], store.Downloaded);
        Assert.True(folders.Has(Blocker));
        Assert.True(profile.On["id-" + Blocker]);
    }

    [Fact]
    public async Task One_that_cant_start_is_said_and_stays_listed()
    {
        settings.SaveExtensions([new() { Name = "Mine", Folder = "folder-mine" }]);

        await extensions.StartAsync(profile, null);

        Assert.Contains("Mine: its folder", extensions.Problem);
        Assert.Single(extensions.List);
    }

    [Fact]
    public async Task Without_a_profile_nothing_runs_and_the_list_is_kept()
    {
        settings.SaveExtensions([new() { Name = "Blocker", Store = Blocker }]);

        await extensions.StartAsync(null, "Extensions can't run here: no engine.");

        Assert.False(extensions.IsRunning);
        Assert.Equal("Extensions can't run here: no engine.", extensions.Problem);
        Assert.Single(extensions.List);
        await Assert.ThrowsAsync<InvalidDataException>(() => extensions.AddFromStoreAsync(Helper, null));
    }

    [Fact]
    public async Task Adding_from_the_store_keeps_it_in_its_own_folder_and_in_settings()
    {
        await extensions.StartAsync(profile, null);
        store.Offered[Blocker] = ("2026.1223.54", Package("uBlock Origin Lite", "2026.1223.54"));

        var added = await extensions.AddFromStoreAsync(Blocker, ["destiny-2"]);

        Assert.Equal("uBlock Origin Lite", added.Name);
        Assert.True(folders.Has(Blocker));
        var saved = Assert.Single(settings.Load().Settings.Extensions);
        Assert.Equivalent(new ExtensionConfig { Name = "uBlock Origin Lite", Store = Blocker, Version = "2026.1223.54", Games = ["destiny-2"] }, saved, strict: true);
        Assert.False(profile.On["id-" + Blocker]);   // no game is open
        await Assert.ThrowsAsync<InvalidDataException>(() => extensions.AddFromStoreAsync(Blocker, null));
    }

    [Fact]
    public async Task An_older_kind_of_extension_is_refused_and_leaves_nothing()
    {
        await extensions.StartAsync(profile, null);
        store.Offered[Blocker] = ("1", Package("Old", "1", manifestVersion: 2));

        var error = await Assert.ThrowsAsync<InvalidDataException>(() => extensions.AddFromStoreAsync(Blocker, null));

        Assert.Contains("older kind of extension", error.Message);
        Assert.False(Directory.Exists(folders.PathOf(Blocker)));
        Assert.Empty(extensions.List);
        Assert.Empty(profile.Added);
    }

    [Fact]
    public async Task Adding_a_folder_copies_it_so_the_original_can_move()
    {
        await extensions.StartAsync(profile, null);
        var source = Path.Combine(root, "mine");
        CrxFile.Unpack(Package("My Helper", "0.1"), source);

        var added = await extensions.AddFromFolderAsync(source, null);
        Directory.Delete(source, true);

        Assert.Equal("folder-my-helper", added.Folder);
        Assert.True(folders.Has("folder-my-helper"));
        Assert.True(profile.On["id-folder-my-helper"]);
    }

    [Fact]
    public async Task Updates_take_newer_versions_into_the_same_folder()
    {
        Unpacked(Blocker, "Blocker", "1");
        Unpacked(Helper, "Helper", "1");
        settings.SaveExtensions([new() { Name = "Blocker", Store = Blocker, Version = "1" }, new() { Name = "Helper", Store = Helper, Version = "1" }]);
        await extensions.StartAsync(profile, null);
        store.Offered[Blocker] = ("2", Package("Blocker", "2"));
        store.Offered[Helper] = ("2", [1, 2, 3]);   // a broken download

        await extensions.UpdateAllAsync();

        Assert.Equal(["2", "1"], settings.Load().Settings.Extensions.Select(e => e.Version));
        Assert.Equal("2", ExtensionManifest.Read(folders.PathOf(Blocker)).Version);
        Assert.Equal("1", ExtensionManifest.Read(folders.PathOf(Helper)).Version);
        Assert.Equal(2, profile.Added.Count(id => id == "id-" + Blocker));
    }

    [Fact]
    public async Task Removing_takes_it_out_of_the_profile_folder_and_list()
    {
        Unpacked(Blocker, "Blocker", "1");
        settings.SaveExtensions([new() { Name = "Blocker", Store = Blocker, Version = "1" }]);
        await extensions.StartAsync(profile, null);

        await extensions.RemoveAsync(Blocker);

        Assert.Empty(profile.On);
        Assert.False(Directory.Exists(folders.PathOf(Blocker)));
        Assert.Empty(extensions.List);
    }

    [Fact]
    public void Games_follow_renames()
    {
        settings.SaveExtensions([new() { Name = "Helper", Folder = "folder-helper", Games = ["old", "other"] }, new() { Name = "Blocker", Store = Blocker }]);

        extensions.FollowRenamedGames(f => f == "old" ? "new" : f);

        Assert.Equal(["new", "other"], extensions.List[0].Games);
        Assert.Null(extensions.List[1].Games);
    }

    [Fact]
    public async Task The_settings_section_asks_every_game_or_only_the_open_one()
    {
        await extensions.StartAsync(profile, null);
        store.Offered[Blocker] = ("1", Package("Blocker", "1"));
        var dialogs = new FakeDialogs();
        var games = new List<GameEntry> { new ReadableGame("destiny-2", Path.Combine(root, "destiny-2"), new GameConfig { Name = "Destiny 2" }, []) };
        var section = new ExtensionsViewModel(extensions, dialogs, dialogs, dialogs, games, "destiny-2");

        dialogs.Answers.Enqueue("not a link");
        await section.AddFromStoreCommand.ExecuteAsync(null);
        Assert.Contains("isn't the address", section.Status);

        dialogs.Answers.Enqueue($"https://chromewebstore.google.com/detail/blocker/{Blocker}");
        dialogs.Answers.Enqueue(1);   // Only in Destiny 2
        await section.AddFromStoreCommand.ExecuteAsync(null);

        var row = Assert.Single(section.Rows);
        Assert.Equal("1, Destiny 2", row.Details);
        Assert.Equal(["destiny-2"], extensions.List[0].Games);

        dialogs.Answers.Enqueue(new ChosenGames(null));
        await row.ChooseGamesCommand.ExecuteAsync(null);
        Assert.Equal("1, every game", section.Rows[0].Details);
    }

    /// <summary>A blocker without a button for every game, a password keeper for every game and a game helper for destiny-2.</summary>
    private async Task StartThree()
    {
        Unpacked(Blocker, "Blocker", "1");
        Unpacked("folder-keeper", "Keeper", "1", popup: "popup/index.html");
        Unpacked(Helper, "Helper", "1", popup: "/helper.html");
        settings.SaveExtensions([
            new() { Name = "Blocker", Store = Blocker },
            new() { Name = "Keeper", Folder = "folder-keeper" },
            new() { Name = "Helper", Store = Helper, Games = ["destiny-2"] },
        ]);
        await extensions.StartAsync(profile, null);
    }

    [Fact]
    public async Task Extensions_with_a_popup_on_in_the_game_have_one_to_open()
    {
        await StartThree();

        Assert.Equal([new ExtensionPage("Keeper", new Uri("chrome-extension://id-folder-keeper/popup/index.html"), Path.Combine(folders.PathOf("folder-keeper"), "i48.png"))],
            extensions.ListPopups("warframe"));
        Assert.Equal(["Keeper", "Helper"], extensions.ListPopups("destiny-2").Select(p => p.Name));
        Assert.Equal("id-" + Helper, extensions.ListPopups("destiny-2")[1].ExtensionId);
        Assert.Equal("Helper", extensions.FindName("id-" + Helper));
        Assert.Null(extensions.FindName("someone-elses"));
    }

    /// <summary>The window with destiny-2 and warframe, and the three extensions started.</summary>
    private async Task<MainViewModel> OpenWindow(FakeDialogs? dialogs = null)
    {
        await StartThree();
        var config = Path.Combine(root, "config");
        foreach (var (game, name) in new[] { ("destiny-2", "Destiny 2"), ("warframe", "Warframe") })
        {
            Directory.CreateDirectory(Path.Combine(config, "games", game));
            File.WriteAllText(Path.Combine(config, "games", game, "game.yaml"), $"name: {name}\n");
        }
        settings.SaveConfigFolder(config);
        return TestWindow.Build(settings, new Sidecar.Core.Apps.AppLauncher(new NoProcesses()), dialogs: dialogs, extensions: extensions);
    }

    [Fact]
    public async Task The_extensions_menu_has_the_open_games_popups()
    {
        var main = await OpenWindow();
        var wanted = new List<ExtensionPage>();
        main.ExtensionPopupWanted += wanted.Add;

        main.SelectedGame = main.Games.Single(g => g.FolderName == "destiny-2");
        Assert.True(main.HasExtensionsMenu);
        Assert.Equal(["Keeper", "Helper"], main.ExtensionButtons.Select(b => b.Name));
        main.ExtensionButtons[1].OpenCommand.Execute(null);
        Assert.Equal("Helper", Assert.Single(wanted).Name);

        main.SelectedGame = main.Games.Single(g => g.FolderName == "warframe");
        Assert.Equal(["Keeper"], main.ExtensionButtons.Select(b => b.Name));
    }

    [Fact]
    public async Task A_page_an_extension_opens_goes_where_list_links_open_named_for_it()
    {
        var main = await OpenWindow();

        main.ShowExtensionPage(new Uri("chrome-extension://id-folder-keeper/welcome.html"));

        var page = Assert.Single(main.Pages, p => p.IsLinked);
        Assert.Equal("Keeper", page.Title);
        Assert.Equal(page, main.SelectedPage);
    }

    [Fact]
    public async Task Add_to_Sidecar_shows_only_over_an_extensions_store_page_and_goes_with_it()
    {
        var main = await OpenWindow();
        main.SelectedGame = main.Games.Single(g => g.FolderName == "warframe");
        main.OpenStoreCommand.Execute(null);
        Assert.False(main.ShowsStoreAdd);   // the store's front page names no extension
        var told = new List<string?>();
        main.PropertyChanged += (_, e) => told.Add(e.PropertyName);
        main.SelectedPage!.Current = new Uri("https://chromewebstore.google.com/detail/dark-reader/ghbmnnjooekpmoecnnnilnnbdlolhkhi");
        Assert.True(main.ShowsStoreAdd);
        Assert.Contains(nameof(MainViewModel.ShowsStoreAdd), told);

        told.Clear();
        main.CloseLinked();
        Assert.True(main.ShowsHome);
        Assert.False(main.ShowsStoreAdd);
        Assert.Contains(nameof(MainViewModel.ShowsStoreAdd), told);
    }

    [Fact]
    public async Task A_store_page_offers_Sidecars_own_add()
    {
        var dialogs = new FakeDialogs();
        var main = await OpenWindow(dialogs);
        main.SelectedGame = main.Games.Single(g => g.FolderName == "warframe");
        const string reader = "ghbmnnjooekpmoecnnnilnnbdlolhkhi";
        store.Offered[reader] = ("4.9", Package("Dark Reader", "4.9"));

        main.OpenStoreCommand.Execute(null);
        Assert.Equal("Chrome Web Store", main.SelectedPage?.Title);
        Assert.Null(main.SelectedPage?.StoreExtensionId);
        var told = new List<string?>();
        main.SelectedPage!.PropertyChanged += (_, e) => told.Add(e.PropertyName);
        main.SelectedPage.Current = new Uri($"https://chromewebstore.google.com/detail/dark-reader/{reader}");
        Assert.Equal(reader, main.SelectedPage.StoreExtensionId);
        Assert.Contains(nameof(PageViewModel.StoreExtensionId), told);   // the Add button shows when it's told

        dialogs.Answers.Enqueue(1);   // Only in Warframe
        await main.AddFromStorePageCommand.ExecuteAsync(null);

        Assert.Equal("Dark Reader is added. Pages opened from now on use it.", main.StatusMessage);
        Assert.Equal(["warframe"], extensions.List.Single(e => e.Store == reader).Games);
    }

    [Fact]
    public async Task Changes_made_in_settings_during_an_update_are_kept()
    {
        Unpacked(Blocker, "Blocker", "1");
        Unpacked(Helper, "Helper", "1");
        Unpacked("folder-mine", "Mine", "1");
        settings.SaveExtensions([new() { Name = "Blocker", Store = Blocker, Version = "1" }, new() { Name = "Helper", Store = Helper, Version = "1" }, new() { Name = "Mine", Folder = "folder-mine" }]);
        await extensions.StartAsync(profile, null);
        store.Offered[Blocker] = ("2", Package("Blocker", "2"));
        store.Offered[Helper] = ("2", Package("Helper", "2"));
        store.Gate = new TaskCompletionSource();

        var updating = extensions.UpdateAllAsync();
        await extensions.RemoveAsync(Helper);
        await extensions.SetOffAsync("folder-mine", true);
        store.Gate.SetResult();
        await updating;

        Assert.Equivalent(new[] { new ExtensionConfig { Name = "Blocker", Store = Blocker, Version = "2" }, new ExtensionConfig { Name = "Mine", Folder = "folder-mine", Off = true } },
            settings.Load().Settings.Extensions, strict: true);
        Assert.False(Directory.Exists(folders.PathOf(Helper)));
        Assert.DoesNotContain("id-" + Helper, profile.On.Keys);
    }

    [Fact]
    public async Task An_updated_extension_stays_off_where_its_game_isnt_open()
    {
        Unpacked(Helper, "Helper", "1");
        settings.SaveExtensions([new() { Name = "Helper", Store = Helper, Version = "1", Games = ["destiny-2"] }]);
        await extensions.StartAsync(profile, null);
        await extensions.SwitchToAsync("warframe");
        store.Offered[Helper] = ("2", Package("Helper", "2"));

        await extensions.UpdateAllAsync();

        Assert.False(profile.On["id-" + Helper]);
    }

    [Fact]
    public async Task An_extension_that_cant_be_saved_is_taken_out_again()
    {
        await extensions.StartAsync(profile, null);
        var source = Path.Combine(root, "mine");
        CrxFile.Unpack(Package("Mine", "1"), source);
        File.WriteAllText(Path.Combine(root, "settings.yaml"), "configFolder: [unclosed\n");

        await Assert.ThrowsAnyAsync<Exception>(() => extensions.AddFromFolderAsync(source, null));

        Assert.Empty(profile.On);
        Assert.False(Directory.Exists(folders.PathOf("folder-mine")));
    }

    [Fact]
    public async Task A_row_acts_on_its_own_extension_after_the_list_changed_elsewhere()
    {
        Unpacked(Blocker, "Blocker", "1");
        Unpacked(Helper, "Helper", "1");
        settings.SaveExtensions([new() { Name = "Blocker", Store = Blocker }, new() { Name = "Helper", Store = Helper }]);
        await extensions.StartAsync(profile, null);
        var dialogs = new FakeDialogs();
        var section = new ExtensionsViewModel(extensions, dialogs, dialogs, dialogs, [], null);
        var helper = section.Rows[1];

        await extensions.RemoveAsync(Blocker);   // as an update or another window might
        Assert.Equal(["Helper"], section.Rows.Select(r => r.Name));
        dialogs.Answers.Enqueue(true);
        await helper.RemoveCommand.ExecuteAsync(null);

        Assert.Empty(extensions.List);
        section.Close();
    }

    [Fact]
    public async Task Choosing_games_starts_from_games_renamed_in_the_same_window()
    {
        settings.SaveExtensions([new() { Name = "Helper", Folder = "folder-helper", Games = ["old"] }]);
        await extensions.StartAsync(profile, null);
        var dialogs = new FakeDialogs();
        var games = new List<GameEntry> { new ReadableGame("new", Path.Combine(root, "new"), new GameConfig { Name = "New" }, []) };
        var section = new ExtensionsViewModel(extensions, dialogs, dialogs, dialogs, games, null, f => f == "old" ? "new" : f);

        Assert.Equal("New", section.Rows[0].Details);
        dialogs.Answers.Enqueue(null);
        await section.Rows[0].ChooseGamesCommand.ExecuteAsync(null);

        Assert.Equal(["new"], dialogs.GamesChosenBefore);
    }

    [Fact]
    public async Task Adding_is_offered_once_extensions_have_started()
    {
        var dialogs = new FakeDialogs();
        var section = new ExtensionsViewModel(extensions, dialogs, dialogs, dialogs, [], null);
        var changed = new List<string?>();
        section.PropertyChanged += (_, e) => changed.Add(e.PropertyName);
        Assert.False(section.CanAdd);

        await extensions.StartAsync(profile, null);

        Assert.True(section.CanAdd);
        Assert.Contains(nameof(ExtensionsViewModel.CanAdd), changed);
    }

    [Fact]
    public async Task A_switch_that_never_finishes_holds_later_ones_only_for_a_while()
    {
        // At startup, switches wait for the extensions to start, which here never happens.
        var engine = BrowserEngine.WaitingToStart(TimeSpan.FromMilliseconds(50));
        var secondRan = false;

        // Each switch reads the open game when it runs, so their order doesn't matter.
        var first = engine.Hold(() => Task.Delay(Timeout.Infinite));
        var second = engine.Hold(() => { secondRan = true; return Task.CompletedTask; });

        await second.WaitAsync(TimeSpan.FromSeconds(5));
        Assert.True(secondRan);
        Assert.False(first.IsCompleted);
    }

    [Fact]
    public void A_copied_folder_doesnt_take_a_listed_extensions_name()
    {
        Assert.Equal("folder-mine-2", folders.NewFolderName("Mine", ["folder-mine"]));
    }

    [Fact]
    public void Updating_at_startup_is_off_until_turned_on_and_kept_in_settings()
    {
        Assert.False(extensions.UpdatesAtStartup);
        extensions.UpdatesAtStartup = true;
        Assert.True(settings.Load().Settings.UpdateExtensions);
        Assert.True(new BrowserExtensions(settings, folders, store).UpdatesAtStartup);
    }

    private sealed class NoProcesses : Sidecar.Core.Apps.IProcessHost
    {
        public IEnumerable<Sidecar.Core.Apps.RunningProcess> Running() => [];
        public void Start(System.Diagnostics.ProcessStartInfo info) { }
    }
}
