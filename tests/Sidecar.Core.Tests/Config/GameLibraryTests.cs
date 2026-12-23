using Sidecar.Core.Config;

namespace Sidecar.Core.Tests.Config;

public class GameLibraryTests
{
    private static void WriteGame(TempDir dir, string folder, string yaml)
    {
        Directory.CreateDirectory(dir.Combine("games", folder));
        File.WriteAllText(dir.Combine("games", folder, "game.yaml"), yaml);
    }

    [Fact]
    public void Loads_games_sorted_by_name_and_skips_folders_without_game_yaml()
    {
        using var dir = new TempDir();
        WriteGame(dir, "zelda", "name: A Link to the Past\n");
        WriteGame(dir, "elden-ring", """
            # comment
            name: Elden Ring
            process: eldenring.exe
            pages:
              - title: Wiki
                url: https://example.com/wiki
            apps:
              - name: Discord
                path: C:\Apps\Discord.exe
                args: ["--x", "y"]
                autostart: true
            futureType:
              - whatever: 1
            """);
        Directory.CreateDirectory(dir.Combine("games", "empty"));

        var games = GameLibrary.Load(dir.Path);

        Assert.Equal(["A Link to the Past", "Elden Ring"], games.Select(g => g.DisplayName));
        var elden = Assert.IsType<ReadableGame>(games[1]).Config;
        Assert.Equal("eldenring.exe", elden.Process);
        Assert.Equal("https://example.com/wiki", elden.Pages.Single().Url);
        Assert.Equal(["--x", "y"], elden.Apps.Single().Args);
        Assert.True(elden.Apps.Single().Autostart);
        Assert.Empty(games[1].Problems);
    }

    [Fact]
    public void Missing_games_folder_gives_no_games()
    {
        using var dir = new TempDir();
        Assert.Empty(GameLibrary.Load(dir.Path));
    }

    [Fact]
    public void Broken_yaml_is_reported_not_thrown()
    {
        using var dir = new TempDir();
        WriteGame(dir, "broken", "name: [unclosed\n");
        var game = Assert.Single(GameLibrary.Load(dir.Path));
        Assert.IsType<UnreadableGame>(game);
        Assert.Equal("broken", game.DisplayName);
        Assert.Contains("game.yaml line", Assert.Single(game.Problems));
    }

    [Fact]
    public void Text_the_yaml_library_chokes_on_is_reported_not_thrown()
    {
        using var dir = new TempDir();
        WriteGame(dir, "bad", "name: [A\npages: }");
        var game = Assert.Single(GameLibrary.Load(dir.Path));
        Assert.IsType<UnreadableGame>(game);
        Assert.Contains("game.yaml", Assert.Single(game.Problems));

        File.WriteAllText(dir.Combine("settings.yaml"), "configFolder: [A\nx: }");
        Assert.NotNull(new SettingsStore(dir.Combine("settings.yaml")).Load().Error);
    }

    [Fact]
    public void Empty_keys_and_empty_file_load_as_empty_lists()
    {
        using var dir = new TempDir();
        WriteGame(dir, "a", "name: A\npages:\napps:\n");
        WriteGame(dir, "b", "");
        var games = GameLibrary.Load(dir.Path);
        Assert.All(games, g => { var config = Assert.IsType<ReadableGame>(g).Config; Assert.Empty(config.Pages); Assert.Empty(config.Apps); });
        Assert.Contains(games, g => g.DisplayName == "b");
    }

    [Fact]
    public void Validation_flags_bad_urls_and_missing_paths()
    {
        var config = new GameConfig
        {
            Pages = [new() { Title = "Bad", Url = "ftp://x" }, new() { Title = "Good", Url = "https://x" }],
            Apps = [new() { Name = "NoPath" }],
        };
        var problems = GameLibrary.Validate(config);
        Assert.Equal(2, problems.Count);
        Assert.Contains("Page 1 (Bad)", problems[0]);
        Assert.Contains("App 1 (NoPath)", problems[1]);
    }
}

public class GameLibraryEmptyItemTests
{
    [Fact]
    public void Empty_list_items_are_reported_not_thrown_and_keep_their_positions()
    {
        using var dir = new TempDir();
        Directory.CreateDirectory(dir.Combine("games", "g"));
        File.WriteAllText(dir.Combine("games", "g", "game.yaml"),
            "name: G\npages:\n  -\n  - title: B\n    url: https://b\napps:\n  -\n  - name: T\n    path: C:\\t.exe\n    args: [a, ~]\n");

        var game = Assert.Single(GameLibrary.Load(dir.Path));

        var config = Assert.IsType<ReadableGame>(game).Config;
        Assert.Equal(["", "B"], config.Pages.Select(p => p.Title));   // index 1 is still B, so edits hit the right item
        Assert.Equal(2, config.Apps.Count);
        Assert.Equal(["a"], config.Apps[1].Args);
        Assert.Contains(game.Problems, p => p.StartsWith("Page 1"));
        Assert.Contains(game.Problems, p => p.StartsWith("App 1"));
    }
}
