namespace Sidecar.Core.IO;

public static class FileNames
{
    private const int Longest = 100;
    private static readonly HashSet<string> Reserved = new(StringComparer.OrdinalIgnoreCase)
    {
        "CON", "PRN", "AUX", "NUL", "CONIN$", "CONOUT$",
        "COM1", "COM2", "COM3", "COM4", "COM5", "COM6", "COM7", "COM8", "COM9",
        "LPT1", "LPT2", "LPT3", "LPT4", "LPT5", "LPT6", "LPT7", "LPT8", "LPT9",
    };

    /// <summary>A file name, without extension, for a title: characters and names Windows won't allow are changed.</summary>
    public static string FromTitle(string title)
    {
        var invalid = Path.GetInvalidFileNameChars();
        var clean = new string(title.Trim().Select(c => invalid.Contains(c) ? '_' : c).ToArray());
        if (clean.Length > Longest) clean = clean[..(char.IsHighSurrogate(clean[Longest - 1]) ? Longest - 1 : Longest)];
        clean = clean.TrimEnd('.', ' ');
        if (clean.Length == 0) return "Untitled";
        // Windows reserves these with any extension: "con.md" is still the console.
        return Reserved.Contains(clean.Split('.')[0].TrimEnd()) ? "_" + clean : clean;
    }

    /// <summary>Whether a name from elsewhere can be a file's name as it is: no folders, nothing Windows refuses or reserves.</summary>
    public static bool IsSafe(string name) =>
        name.Length is > 0 and <= 255
        && name.IndexOfAny([.. Path.GetInvalidFileNameChars(), '/', '\\', ':']) < 0
        && name == name.Trim().TrimEnd('.')
        && name is not ("." or "..")
        && !Reserved.Contains(name.Split('.')[0].TrimEnd());

    /// <summary>The name with the extension, with " 2", " 3"... when that's taken.</summary>
    public static string Unused(string name, string extension, Func<string, bool> taken)
    {
        var file = name + extension;
        for (var n = 2; taken(file); n++) file = $"{name} {n}{extension}";
        return file;
    }
}
