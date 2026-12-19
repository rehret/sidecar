namespace Sidecar.Core.IO;

/// <summary>Files as bytes.</summary>
public static class WholeFile
{
    private const int Tries = 5;
    private static readonly TimeSpan Between = TimeSpan.FromMilliseconds(40);

    /// <summary>Writes through a temporary file, so there's never half a file.</summary>
    /// <param name="written">Runs once the data is on the disk, before it takes its name.</param>
    public static void Write(string path, byte[] data, Action? written = null)
    {
        Directory.CreateDirectory(Path.GetDirectoryName(path)!);
        var temp = Path.Combine(Path.GetDirectoryName(path)!, $".{Guid.NewGuid():N}.tmp");
        try
        {
            File.WriteAllBytes(temp, data);
            written?.Invoke();
            Move(temp, path);
        }
        finally { File.Delete(temp); }
    }

    /// <summary>Tries again for a moment: Sidecar's own previews, a sync program or a virus scanner may be reading the file.</summary>
    private static void Move(string from, string to)
    {
        for (var left = Tries - 1; ; left--)
        {
            try { File.Move(from, to, overwrite: true); return; }
            catch (Exception e) when (left > 0 && e is (IOException or UnauthorizedAccessException)) { Thread.Sleep(Between); }
        }
    }

    /// <summary>The same contents, where no file is the same as no file.</summary>
    public static bool SameAs(this byte[]? a, byte[]? b) => a is null || b is null ? a is null && b is null : a.AsSpan().SequenceEqual(b);
}
