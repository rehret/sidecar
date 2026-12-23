using System.Drawing;
using System.Drawing.Imaging;

namespace Sidecar.App.Services.Pictures;

/// <summary>Where a game's icon can come from, and word that one changed.</summary>
public static class GameIcons
{
    private const int Size = 64;

    /// <summary>A game's icon was set or removed. Gives the game's folder.</summary>
    public static event Action<string>? Changed;

    public static void ReportChanged(string gameFolder) => Changed?.Invoke(gameFolder);

    /// <summary>An image as it is, or a program's own icon as a PNG.</summary>
    public static byte[] ReadIcon(string path)
    {
        if (!Path.GetExtension(path).Equals(".exe", StringComparison.OrdinalIgnoreCase)) return File.ReadAllBytes(path);
        if (!OperatingSystem.IsWindowsVersionAtLeast(6, 1)) throw new ArgumentException("Taking the icon out of a program only works on Windows.");
        using var icon = Icon.ExtractIcon(path, 0, Size) ?? throw new ArgumentException("That program has no icon.");
        using var image = icon.ToBitmap();
        using var data = new MemoryStream();
        image.Save(data, ImageFormat.Png);
        return data.ToArray();
    }
}
