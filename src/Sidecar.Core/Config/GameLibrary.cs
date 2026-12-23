using Sidecar.Core.Yaml;
using YamlDotNet.Core;
using YamlDotNet.Serialization;
using YamlDotNet.Serialization.NamingConventions;

namespace Sidecar.Core.Config;

/// <summary>Finds and reads the games in a config folder: games/&lt;folder&gt;/game.yaml.</summary>
public static class GameLibrary
{
    public const string GamesFolderName = "games";
    public const string GameFileName = "game.yaml";
    public const string NotesFolderName = "notes";

    // Unknown keys are ignored so a config written by a newer Sidecar still loads.
    private static readonly IDeserializer Deserializer = new DeserializerBuilder()
        .WithNamingConvention(CamelCaseNamingConvention.Instance)
        .IgnoreUnmatchedProperties()
        .Build();

    public static string GamesFolder(string configFolder) => Path.Combine(configFolder, GamesFolderName);

    /// <summary>Every folder under games/ that holds a game.yaml, sorted by display name.</summary>
    public static IReadOnlyList<GameEntry> Load(string configFolder)
    {
        var games = GamesFolder(configFolder);
        if (!Directory.Exists(games)) return [];
        return Directory.EnumerateDirectories(games)
            .Where(d => File.Exists(Path.Combine(d, GameFileName)))
            .Select(LoadGame)
            .OrderBy(g => g.DisplayName, StringComparer.CurrentCultureIgnoreCase)
            .ToList();
    }

    public static GameEntry LoadGame(string folderPath)
    {
        var folderName = Path.GetFileName(folderPath.TrimEnd(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar));
        string text;
        try { text = File.ReadAllText(Path.Combine(folderPath, GameFileName)); }
        catch (IOException e) { return new UnreadableGame(folderName, folderPath, [$"Can't read {GameFileName}: {e.Message}"]); }
        catch (UnauthorizedAccessException e) { return new UnreadableGame(folderName, folderPath, [$"Can't read {GameFileName}: {e.Message}"]); }

        GameConfig? config;
        try { config = Parse(text); }
        catch (YamlException e) { return new UnreadableGame(folderName, folderPath, [$"{GameFileName}{(e.Start.Line > 0 ? $" line {e.Start.Line}" : "")}: {e.Message}"]); }

        config ??= new GameConfig();
        return new ReadableGame(folderName, folderPath, config, Validate(config));
    }

    public static GameConfig? Parse(string yaml)
    {
        var config = YamlFile.Read(() => Deserializer.Deserialize<GameConfig?>(yaml));
        if (config is null) return null;
        // YamlDotNet leaves a list null when its key is present but empty ("pages:"), and an item
        // null when it's a bare "-". Empty items become blank entries rather than being dropped,
        // so list positions still match the file for the settings screens' edits; Validate flags them.
        config.Pages = (config.Pages ?? []).Select(p => p ?? new PageConfig()).ToList();
        config.Apps = (config.Apps ?? []).Select(a => a ?? new AppConfig()).ToList();
        foreach (var app in config.Apps)
        {
            app.Args = (app.Args ?? []).Where(a => a is not null).ToList();
            app.Name ??= "";
            app.Path ??= "";
        }
        foreach (var page in config.Pages)
        {
            page.Title ??= "";
            page.Url ??= "";
        }
        config.Name ??= "";
        config.Lookup = (config.Lookup ?? []).Select(l => l ?? new LookupConfig()).ToList();
        foreach (var lookup in config.Lookup) (lookup.Name, lookup.Url) = (lookup.Name ?? "", lookup.Url ?? "");
        return config;
    }

    /// <summary>Problems that don't stop the game loading; the window shows them beside the game.</summary>
    public static IReadOnlyList<string> Validate(GameConfig config)
    {
        var problems = new List<string>();
        for (var i = 0; i < config.Pages.Count; i++)
        {
            var page = config.Pages[i];
            if (!IsWebUrl(page.Url) && !(page.Url.Length == 0 && !string.IsNullOrWhiteSpace(page.Card))) problems.Add($"Page {i + 1} ({Label(page.Title)}): url must start with http:// or https://");
        }
        for (var i = 0; i < config.Apps.Count; i++)
        {
            var app = config.Apps[i];
            if (string.IsNullOrWhiteSpace(app.Path)) problems.Add($"App {i + 1} ({Label(app.Name)}): path is missing");
        }
        foreach (var lookup in config.Lookup.Where(l => !LookupConfig.IsUsable(l.Url))) problems.Add($"Look-up ({Label(lookup.Name)}): {LookupConfig.Wanted}");
        return problems;
    }

    public static bool IsWebUrl(string? url) =>
        Uri.TryCreate(url, UriKind.Absolute, out var uri) && (uri.Scheme == Uri.UriSchemeHttp || uri.Scheme == Uri.UriSchemeHttps);

    private static string Label(string s) => string.IsNullOrWhiteSpace(s) ? "untitled" : s;
}
