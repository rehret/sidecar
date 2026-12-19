namespace Sidecar.Core.IO;

/// <summary>Files as bytes.</summary>
public static class WholeFile
{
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
            File.Move(temp, path, overwrite: true);
        }
        finally { File.Delete(temp); }
    }

    /// <summary>The same contents, where no file is the same as no file.</summary>
    public static bool SameAs(this byte[]? a, byte[]? b) => a is null || b is null ? a is null && b is null : a.AsSpan().SequenceEqual(b);
}
