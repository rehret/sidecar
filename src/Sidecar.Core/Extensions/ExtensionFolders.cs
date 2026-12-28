namespace Sidecar.Core.Extensions;

/// <summary>
/// Where extensions are kept unpacked, one folder each. An extension's id comes from its folder's path, so a
/// folder never moves; an update swaps new files into the same place.
/// </summary>
public sealed class ExtensionFolders(string root)
{
    public static string ForCurrentUser =>
        Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "Sidecar", "Extensions");

    public string Root => root;

    public string PathOf(string folderName) => Path.Combine(root, folderName);

    public bool Has(string folderName) => folderName.Length > 0 && File.Exists(Path.Combine(PathOf(folderName), "manifest.json"));

    /// <summary>Fills a new folder, then swaps it in for the one of that name, so a failure halfway leaves the old one.</summary>
    public string Replace(string folderName, Action<string> fill)
    {
        Directory.CreateDirectory(root);
        var final = PathOf(folderName);
        var incoming = final + ".new";
        var outgoing = final + ".old";
        DeleteIfThere(incoming);
        DeleteIfThere(outgoing);
        Directory.CreateDirectory(incoming);
        try { fill(incoming); }
        catch
        {
            DeleteIfThere(incoming);
            throw;
        }
        var hadOne = Directory.Exists(final);
        if (hadOne) Directory.Move(final, outgoing);
        try { Directory.Move(incoming, final); }
        catch
        {
            if (hadOne) Directory.Move(outgoing, final);
            DeleteIfThere(incoming);
            throw;
        }
        // The new files are in; a locked old file only leaves the old folder behind, which the next swap deletes.
        try { DeleteIfThere(outgoing); }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException) { }
        return final;
    }

    /// <summary>A name for a folder copied in, from the extension's name, that no other extension has, on disk or listed.</summary>
    public string NewFolderName(string name, IEnumerable<string>? listed = null)
    {
        var taken = new HashSet<string>(listed ?? [], StringComparer.OrdinalIgnoreCase);
        var bare = new string(name.Select(c => char.IsLetterOrDigit(c) ? char.ToLowerInvariant(c) : '-').ToArray()).Trim('-');
        if (bare.Length == 0) bare = "extension";
        var candidate = $"folder-{bare}";
        for (var n = 2; Directory.Exists(PathOf(candidate)) || taken.Contains(candidate); n++) candidate = $"folder-{bare}-{n}";
        return candidate;
    }

    /// <summary>Copies a folder's files into a new one of Sidecar's.</summary>
    public static void Copy(string from, string to)
    {
        foreach (var directory in Directory.EnumerateDirectories(from, "*", SearchOption.AllDirectories))
            Directory.CreateDirectory(Path.Combine(to, Path.GetRelativePath(from, directory)));
        foreach (var file in Directory.EnumerateFiles(from, "*", SearchOption.AllDirectories))
            File.Copy(file, Path.Combine(to, Path.GetRelativePath(from, file)), overwrite: true);
    }

    public void Delete(string folderName) => DeleteIfThere(PathOf(folderName));

    private static void DeleteIfThere(string folder)
    {
        if (Directory.Exists(folder)) Directory.Delete(folder, recursive: true);
    }
}
