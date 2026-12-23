using Sidecar.App.Services.Pictures;

namespace Sidecar.App.Tests;

public sealed class SteamLibraryTests : IDisposable
{
    private readonly string folder = Directory.CreateTempSubdirectory("sidecar-steam").FullName;
    public void Dispose() => Directory.Delete(folder, true);

    private string Write(string file, string text)
    {
        var path = Path.Combine([folder, .. file.Split('/')]);
        Directory.CreateDirectory(Path.GetDirectoryName(path)!);
        File.WriteAllText(path, text);
        return path;
    }

    [Fact]
    public void Finds_the_picture_of_the_game_with_that_name_in_any_library()
    {
        var other = Path.Combine(folder, "other");
        Write("steam/steamapps/libraryfolders.vdf", $"\"libraryfolders\"\n{{\n\"0\"\n{{\n\"path\"\t\t\"{other.Replace("\\", "\\\\")}\"\n}}\n}}");
        Write("steam/steamapps/appmanifest_1.acf", "\"AppState\"\n{\n\"name\"\t\t\"Classic Marathon\"\n}");
        Write("other/steamapps/appmanifest_2.acf", "\"AppState\"\n{\n\"name\"\t\t\"Marathon™\"\n}");
        Write("steam/appcache/librarycache/1/library_hero.jpg", "");
        var wanted = Write("steam/appcache/librarycache/2/abc/library_hero.jpg", "");
        var steam = new SteamLibrary(Path.Combine(folder, "steam"));
        Assert.Equal(wanted, steam.FindWidePicture("marathon"));
        Assert.Null(steam.FindWidePicture("Elsewhere"));
        Write("steam/appcache/librarycache/2/logo.jpg", "");
        Assert.Null(steam.FindIcon("Marathon"));
        var icon = Write($"steam/appcache/librarycache/2/{new string('a', 40)}.jpg", "");
        Assert.Equal(icon, steam.FindIcon("Marathon"));
        Assert.Null(new SteamLibrary(null).FindWidePicture("Marathon"));
        Assert.Null(new SteamLibrary(Path.Combine(folder, "gone")).FindWidePicture("Marathon"));
    }
}
