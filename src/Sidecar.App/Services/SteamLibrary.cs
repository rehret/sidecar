using System.Text.RegularExpressions;
using Microsoft.Win32;

namespace Sidecar.App.Services;

/// <summary>Finds the wide picture Steam already keeps on this computer for an installed game. Only a convenience: without Steam it finds nothing.</summary>
public sealed partial class SteamLibrary(string? folder)
{
    public static SteamLibrary ForThisMachine()
    {
        try { return new(OperatingSystem.IsWindows() ? Registry.GetValue(@"HKEY_CURRENT_USER\Software\Valve\Steam", "SteamPath", null) as string : null); }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException or System.Security.SecurityException) { return new(null); }
    }

    /// <summary>The game has to be installed under the same name; "Classic Marathon" isn't "Marathon".</summary>
    public string? PictureFor(string game)
    {
        if (folder is null || Plain(game).Length == 0) return null;
        try
        {
            foreach (var apps in Libraries().Select(l => Path.Combine(l, "steamapps")).Where(Directory.Exists))
                foreach (var manifest in Directory.EnumerateFiles(apps, "appmanifest_*.acf"))
                {
                    if (Value(File.ReadAllText(manifest), "name") is not { } name || Plain(name) != Plain(game)) continue;
                    var id = Path.GetFileNameWithoutExtension(manifest)["appmanifest_".Length..];
                    var cache = Path.Combine(folder, "appcache", "librarycache");
                    var pictures = Directory.Exists(Path.Combine(cache, id)) ? Directory.EnumerateFiles(Path.Combine(cache, id), "library_hero.*", SearchOption.AllDirectories) : [];
                    if (pictures.Append(Path.Combine(cache, id + "_library_hero.jpg")).FirstOrDefault(File.Exists) is { } found) return found;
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

    [GeneratedRegex("\"([^\"]+)\"\\s+\"([^\"]*)\"")]
    private static partial Regex Pair();
}
