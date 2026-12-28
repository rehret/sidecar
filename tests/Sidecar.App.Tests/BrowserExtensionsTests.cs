using System.IO.Compression;
using Sidecar.App.Services;
using Sidecar.App.ViewModels.Settings;
using Sidecar.Core.Config;
using Sidecar.Core.Extensions;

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

        public Task<byte[]> DownloadAsync(StoreRelease release)
        {
            Downloaded.Add(release.Address);
            return Task.FromResult(Offered[release.Address].Package);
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
            On.TryAdd(id, true);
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

        await extensions.RemoveAsync(0);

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

    [Fact]
    public async Task The_page_bar_has_the_open_games_buttons_and_the_panel_closes_with_its_extension()
    {
        await StartThree();
        var config = Path.Combine(root, "config");
        foreach (var (game, name) in new[] { ("destiny-2", "Destiny 2"), ("warframe", "Warframe") })
        {
            Directory.CreateDirectory(Path.Combine(config, "games", game));
            File.WriteAllText(Path.Combine(config, "games", game, "game.yaml"), $"name: {name}\n");
        }
        settings.SaveConfigFolder(config);
        var main = TestWindow.Build(settings, new Sidecar.Core.Apps.AppLauncher(new NoProcesses()), extensions: extensions);

        main.SelectedGame = main.Games.Single(g => g.FolderName == "destiny-2");
        Assert.Equal(["Keeper", "Helper"], main.ExtensionButtons.Select(b => b.Name));

        main.ExtensionButtons[1].OpenCommand.Execute(null);
        Assert.Equal("Helper", main.OpenExtensionPage?.Name);
        main.ExtensionButtons[1].OpenCommand.Execute(null);   // its button again closes it
        Assert.Null(main.OpenExtensionPage);

        main.ExtensionButtons[1].OpenCommand.Execute(null);
        main.SelectedGame = main.Games.Single(g => g.FolderName == "warframe");
        Assert.Equal(["Keeper"], main.ExtensionButtons.Select(b => b.Name));
        Assert.Null(main.OpenExtensionPage);

        main.ShowExtensionPage(new Uri("chrome-extension://id-folder-keeper/welcome.html"));
        Assert.Equal(new ExtensionPage("Keeper", new Uri("chrome-extension://id-folder-keeper/welcome.html")), main.OpenExtensionPage);
    }

    private sealed class NoProcesses : Sidecar.Core.Apps.IProcessHost
    {
        public IEnumerable<Sidecar.Core.Apps.RunningProcess> Running() => [];
        public void Start(System.Diagnostics.ProcessStartInfo info) { }
    }
}
