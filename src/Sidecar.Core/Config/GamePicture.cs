using Sidecar.Core.IO;
using Sidecar.Core.Notes;

namespace Sidecar.Core.Config;

/// <summary>A game's wide picture and its small icon: "picture" and "icon" with an image extension in the game's folder, wherever they came from.</summary>
public static class GamePicture
{
    public const string Picture = "picture", Icon = "icon";
    private static readonly string[] Extensions = [".jpg", ".png", ".webp", ".gif", ".bmp", ".jpeg", ".ico"];

    /// <summary>Whether a file name is one of a game's own pictures: icon or picture, with an extension Sidecar shows.</summary>
    public static bool IsPictureFile(string fileName) =>
        new[] { Picture, Icon }.Contains(Path.GetFileNameWithoutExtension(fileName), StringComparer.OrdinalIgnoreCase)
        && Extensions.Contains(Path.GetExtension(fileName), StringComparer.OrdinalIgnoreCase);

    public static string? Find(string gameFolder, string name = Picture) => Extensions.Select(e => Path.Combine(gameFolder, name + e)).FirstOrDefault(File.Exists);

    /// <summary>Gives the game a picture or an icon. The one it had goes to the Recycle Bin.</summary>
    public static void Set(string gameFolder, byte[] data, IRecycleBin recycleBin, string name = Picture)
    {
        if (ImageFile.ExtensionOf(data) is not { } extension || !Extensions.Contains(extension)) throw new ArgumentException("That isn't a picture Sidecar can show. JPEG, PNG and WebP work.");
        if (!Directory.Exists(gameFolder)) throw new DirectoryNotFoundException("The game's folder no longer exists; nothing was changed.");
        WholeFile.Write(Path.Combine(gameFolder, name + extension), data, () => Remove(gameFolder, recycleBin, name));
    }

    public static void Remove(string gameFolder, IRecycleBin recycleBin, string name = Picture)
    {
        while (Find(gameFolder, name) is { } path) recycleBin.Delete(path);
    }
}
