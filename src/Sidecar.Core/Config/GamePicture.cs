using Sidecar.Core.IO;
using Sidecar.Core.Notes;

namespace Sidecar.Core.Config;

/// <summary>A game's picture: "picture" with an image extension in the game's folder, wherever it came from.</summary>
public static class GamePicture
{
    private static readonly string[] Extensions = [".jpg", ".png", ".webp", ".gif", ".bmp", ".jpeg"];

    public static string? Find(string gameFolder) => Extensions.Select(e => Path.Combine(gameFolder, "picture" + e)).FirstOrDefault(File.Exists);

    /// <summary>Gives the game a picture. The one it had goes to the Recycle Bin.</summary>
    public static void Set(string gameFolder, byte[] data, IRecycleBin recycleBin)
    {
        if (ImageFile.ExtensionOf(data) is not { } extension || !Extensions.Contains(extension)) throw new ArgumentException("That isn't a picture Sidecar can show. JPEG, PNG and WebP work.");
        if (!Directory.Exists(gameFolder)) throw new DirectoryNotFoundException("The game's folder no longer exists; nothing was changed.");
        Remove(gameFolder, recycleBin);
        ImageFile.Write(Path.Combine(gameFolder, "picture" + extension), data);
    }

    public static void Remove(string gameFolder, IRecycleBin recycleBin)
    {
        while (Find(gameFolder) is { } path) recycleBin.Delete(path);
    }
}
