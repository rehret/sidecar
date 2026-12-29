using System.Text.RegularExpressions;

namespace Sidecar.Core.IO;

/// <summary>Pictures pasted into a Markdown text: saved in the pictures folder beside it and linked by a relative path, so other Markdown viewers show them too.</summary>
public static partial class PastedPictures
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

    /// <summary>The names of the pictures a text shows from its pictures folder, each once.</summary>
    public static IReadOnlyList<string> NamesIn(string text) =>
        Linked().Matches(text).Select(m => m.Groups["name"].Value).Distinct(StringComparer.OrdinalIgnoreCase).ToList();

    /// <summary>The text with its links pointing at the pictures' new names, all in one pass, so a new name is never renamed again.</summary>
    /// <param name="names">Each old name and its new one; the dictionary should ignore case, as file names do.</param>
    public static string Rename(string text, IReadOnlyDictionary<string, string> names) =>
        Linked().Replace(text, m => names.TryGetValue(m.Groups["name"].Value, out var to) ? m.Value.Replace(FolderName + "/" + m.Groups["name"].Value, FolderName + "/" + to) : m.Value);

    /// <summary>A name not in the folder: the name itself, or with -2, -3... before its extension. No spaces, which would end a Markdown link.</summary>
    public static string FreeName(string folder, string name)
    {
        var (stem, extension) = (Path.GetFileNameWithoutExtension(name), Path.GetExtension(name));
        var free = name;
        for (var count = 2; File.Exists(Path.Combine(folder, free)); count++) free = $"{stem}-{count}{extension}";
        return free;
    }

    // ![...](pictures/name), as SaveBeside writes it.
    [GeneratedRegex(@"\]\(" + FolderName + @"/(?<name>[^)\s/\\]+)\)")]
    private static partial Regex Linked();

    private static string UnusedName(string folder, string stem, string extension)
    {
        var count = 1;
        while (File.Exists(Path.Combine(folder, $"{stem}-{count}{extension}"))) count++;
        return $"{stem}-{count}{extension}";
    }
}
