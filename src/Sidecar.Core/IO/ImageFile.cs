namespace Sidecar.Core.IO;

/// <summary>Image files, told apart by what's in them: names and addresses often lie.</summary>
public static class ImageFile
{
    /// <summary>The usual extension, or null when it isn't an image Sidecar shows.</summary>
    public static string? ExtensionOf(ReadOnlySpan<byte> data) =>
        data.StartsWith((ReadOnlySpan<byte>)[0xFF, 0xD8, 0xFF]) ? ".jpg"
        : data.StartsWith((ReadOnlySpan<byte>)[0x89, 0x50, 0x4E, 0x47]) ? ".png"
        : data.Length > 12 && data.StartsWith("RIFF"u8) && data[8..].StartsWith("WEBP"u8) ? ".webp"
        : data.StartsWith("GIF8"u8) ? ".gif"
        : data.StartsWith((ReadOnlySpan<byte>)[0, 0, 1, 0]) ? ".ico"
        : data.StartsWith("BM"u8) ? ".bmp"
        : null;

    /// <summary>Writes through a temporary file, so there's never half a picture.</summary>
    /// <param name="written">Runs once the data is on the disk, before it takes its name.</param>
    public static void Write(string path, byte[] data, Action? written = null)
    {
        Directory.CreateDirectory(Path.GetDirectoryName(path)!);
        var temp = Path.Combine(Path.GetDirectoryName(path)!, $".{Guid.NewGuid():N}.tmp");
        try
        {
            File.WriteAllBytes(temp, data);
            written?.Invoke();
            File.Move(temp, path, overwrite: true);
        }
        finally { File.Delete(temp); }
    }
}
