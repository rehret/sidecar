namespace Sidecar.Core.Notes;

/// <summary>Reads what's in the notes, each again only when it changed.</summary>
public sealed class NoteReader
{
    private const long LargestNote = 5_000_000;

    private Dictionary<string, (DateTime Changed, long Size, NoteContents Contents)> known = new(StringComparer.OrdinalIgnoreCase);

    /// <summary>One that can't be read now is left out: the notes panel says what's wrong with it.</summary>
    public IReadOnlyList<NoteContents> Read(IReadOnlyList<string> paths)
    {
        var now = new Dictionary<string, (DateTime, long, NoteContents)>(StringComparer.OrdinalIgnoreCase);
        var found = new List<NoteContents>();
        foreach (var path in paths)
        {
            try
            {
                var file = new FileInfo(path);
                if (file.Length > LargestNote) continue;
                var contents = known.TryGetValue(path, out var old) && old.Changed == file.LastWriteTimeUtc && old.Size == file.Length ? old.Contents : NoteContents.Read(path);
                now[path] = (file.LastWriteTimeUtc, file.Length, contents);
                found.Add(contents);
            }
            catch (Exception e) when (e is IOException or UnauthorizedAccessException) { }
        }
        known = now;
        return found;
    }
}
