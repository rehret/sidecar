using System.Text.RegularExpressions;
using Microsoft.Win32;

namespace Sidecar.App.Services.Pictures;

/// <summary>
/// Finds the wide picture and the icon Steam already keeps on this computer for an installed game. Only a
/// convenience: without Steam it finds nothing.
/// </summary>
/// <param name="steamFolder">Where Steam is installed, or null when it isn't.</param>
public sealed partial class SteamLibrary(string? steamFolder)
{
    public static SteamLibrary ForThisMachine()
    {
        try
        {
            var folder = OperatingSystem.IsWindows() ? Registry.GetValue(@"HKEY_CURRENT_USER\Software\Valve\Steam", "SteamPath", null) as string : null;
            return new SteamLibrary(folder);
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException or System.Security.SecurityException)
        {
            return new SteamLibrary(null);
        }
    }

    /// <summary>The path of the wide picture Steam shows above a game in its library, or null.</summary>
    public string? FindWidePicture(string game) => FindCachedFile(game, (cache, appId) =>
        ListFilesIn(Path.Combine(cache, appId), "library_hero.*", SearchOption.AllDirectories)
            .Append(Path.Combine(cache, appId + "_library_hero.jpg")));

    /// <summary>The path of a game's icon, or null. The icon is the one file in its folder that's named by its hash.</summary>
    public string? FindIcon(string game) => FindCachedFile(game, (cache, appId) =>
        ListFilesIn(Path.Combine(cache, appId), "*.jpg", SearchOption.TopDirectoryOnly)
            .Where(file => HashPattern().IsMatch(Path.GetFileNameWithoutExtension(file)))
            .Append(Path.Combine(cache, appId + "_icon.jpg")));

    private static IEnumerable<string> ListFilesIn(string folder, string pattern, SearchOption depth) =>
        Directory.Exists(folder) ? Directory.EnumerateFiles(folder, pattern, depth) : [];

    /// <summary>
    /// The first file that exists among the candidates for the installed game with this name. The game has to be
    /// installed under the same name; "Classic Marathon" isn't "Marathon".
    /// </summary>
    /// <param name="candidates">Given Steam's picture cache folder and the game's app id, the paths to try in order.</param>
    private string? FindCachedFile(string game, Func<string, string, IEnumerable<string>> candidates)
    {
        if (steamFolder is null || Simplify(game).Length == 0) return null;
        var cache = Path.Combine(steamFolder, "appcache", "librarycache");
        try
        {
            foreach (var appId in FindAppIds(game))
            {
                if (candidates(cache, appId).FirstOrDefault(File.Exists) is { } found) return found;
            }
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException)
        {
            // Steam is updating, or a drive is gone.
        }
        return null;
    }

    /// <summary>The app ids of installed games with this name, read from Steam's manifest files in every library folder.</summary>
    private IEnumerable<string> FindAppIds(string game)
    {
        var appsFolders = FindLibraryFolders().Select(library => Path.Combine(library, "steamapps")).Where(Directory.Exists);
        foreach (var apps in appsFolders)
        {
            foreach (var manifest in Directory.EnumerateFiles(apps, "appmanifest_*.acf"))
            {
                var name = ReadValue(File.ReadAllText(manifest), "name");
                if (name is null || Simplify(name) != Simplify(game)) continue;
                yield return Path.GetFileNameWithoutExtension(manifest)["appmanifest_".Length..];
            }
        }
    }

    /// <summary>Every folder Steam installs games into: the ones its library list names, and its own.</summary>
    private IEnumerable<string> FindLibraryFolders()
    {
        var libraryList = Path.Combine(steamFolder!, "steamapps", "libraryfolders.vdf");
        var listed = File.Exists(libraryList)
            ? KeyValuePattern().Matches(File.ReadAllText(libraryList)).Where(match => match.Groups[1].Value == "path").Select(match => match.Groups[2].Value.Replace(@"\\", @"\"))
            : [];
        return listed.Append(steamFolder!).Distinct(StringComparer.OrdinalIgnoreCase);
    }

    /// <summary>The first value with this key in one of Steam's text files, or null.</summary>
    private static string? ReadValue(string text, string key) =>
        KeyValuePattern().Matches(text).FirstOrDefault(match => match.Groups[1].Value == key)?.Groups[2].Value;

    /// <summary>A name without case, spaces and signs such as ™, so names can be compared.</summary>
    private static string Simplify(string name) => string.Concat(name.Where(char.IsLetterOrDigit)).ToLowerInvariant();

    [GeneratedRegex("^[0-9a-f]{40}$")]
    private static partial Regex HashPattern();

    /// <summary>A line of Steam's text files: "key" "value".</summary>
    [GeneratedRegex("\"([^\"]+)\"\\s+\"([^\"]*)\"")]
    private static partial Regex KeyValuePattern();
}
