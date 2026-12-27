namespace Sidecar.Core.IO;

/// <summary>Pictures pasted into a Markdown text: saved in the pictures folder beside it and linked by a relative path, so other Markdown viewers show them too.</summary>
public static class PastedPictures
{
    public const string FolderName = "pictures";

    /// <summary>Saves the picture beside the text and returns the Markdown that shows it, or null when it isn't a picture Sidecar shows.</summary>
    /// <remarks>Names are the date and a count, with no spaces, since a space would end a Markdown link.</remarks>
    public static string? SaveBeside(string textPath, byte[] data, DateOnly today)
    {
        if (ImageFile.ExtensionOf(data) is not { } extension) return null;
        var folder = Path.Combine(Path.GetDirectoryName(textPath)!, FolderName);
        var name = UnusedName(folder, today.ToString("yyyy-MM-dd"), extension);
        WholeFile.Write(Path.Combine(folder, name), data);
        return $"![]({FolderName}/{name})";
    }

    private static string UnusedName(string folder, string stem, string extension)
    {
        var count = 1;
        while (File.Exists(Path.Combine(folder, $"{stem}-{count}{extension}"))) count++;
        return $"{stem}-{count}{extension}";
    }
}
