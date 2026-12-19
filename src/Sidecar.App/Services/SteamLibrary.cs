using System.Text.RegularExpressions;
using Microsoft.Win32;

namespace Sidecar.App.Services;

/// <summary>Finds the wide picture and the icon Steam already keeps on this computer for an installed game. Only a convenience: without Steam it finds nothing.</summary>
public sealed partial class SteamLibrary(string? folder)
{
    public static SteamLibrary ForThisMachine()
    {
        try { return new(OperatingSystem.IsWindows() ? Registry.GetValue(@"HKEY_CURRENT_USER\Software\Valve\Steam", "SteamPath", null) as string : null); }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException or System.Security.SecurityException) { return new(null); }
    }

    public string? PictureFor(string game) => Find(game, (cache, id) =>
        (Directory.Exists(Path.Combine(cache, id)) ? Directory.EnumerateFiles(Path.Combine(cache, id), "library_hero.*", SearchOption.AllDirectories) : [])
            .Append(Path.Combine(cache, id + "_library_hero.jpg")));

    /// <summary>The icon is the one file beside the others that's named by its hash.</summary>
    public string? IconFor(string game) => Find(game, (cache, id) =>
        (Directory.Exists(Path.Combine(cache, id)) ? Directory.EnumerateFiles(Path.Combine(cache, id), "*.jpg").Where(f => Hash().IsMatch(Path.GetFileNameWithoutExtension(f))) : [])
            .Append(Path.Combine(cache, id + "_icon.jpg")));

    /// <summary>The game has to be installed under the same name; "Classic Marathon" isn't "Marathon".</summary>
    private string? Find(string game, Func<string, string, IEnumerable<string>> files)
    {
        if (folder is null || Plain(game).Length == 0) return null;
        try
        {
            foreach (var apps in Libraries().Select(l => Path.Combine(l, "steamapps")).Where(Directory.Exists))
                foreach (var manifest in Directory.EnumerateFiles(apps, "appmanifest_*.acf"))
                {
                    if (Value(File.ReadAllText(manifest), "name") is not { } name || Plain(name) != Plain(game)) continue;
                    var id = Path.GetFileNameWithoutExtension(manifest)["appmanifest_".Length..];
                    if (files(Path.Combine(folder, "appcache", "librarycache"), id).FirstOrDefault(File.Exists) is { } found) return found;
                }
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException) { }   // Steam is updating, or a drive is gone
        return null;
    }

    private IEnumerable<string> Libraries()
    {
        var list = Path.Combine(folder!, "steamapps", "libraryfolders.vdf");
        var paths = File.Exists(list) ? Pair().Matches(File.ReadAllText(list)).Where(m => m.Groups[1].Value == "path").Select(m => m.Groups[2].Value.Replace(@"\\", @"\")) : [];
        return paths.Append(folder!).Distinct(StringComparer.OrdinalIgnoreCase);
    }

    private static string? Value(string text, string key) => Pair().Matches(text).FirstOrDefault(m => m.Groups[1].Value == key)?.Groups[2].Value;

    /// <summary>Without case, spaces and signs such as ™.</summary>
    private static string Plain(string name) => string.Concat(name.Where(char.IsLetterOrDigit)).ToLowerInvariant();

    [GeneratedRegex("^[0-9a-f]{40}$")]
    private static partial Regex Hash();

    [GeneratedRegex("\"([^\"]+)\"\\s+\"([^\"]*)\"")]
    private static partial Regex Pair();
}
