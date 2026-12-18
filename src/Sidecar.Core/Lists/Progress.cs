namespace Sidecar.Core.Lists;

/// <summary>One playthrough's progress. Have is what the player holds now.</summary>
public sealed record Progress(
    string Name, IReadOnlyDictionary<string, int> Have, IReadOnlyList<EntryProgress> Entries,
    IReadOnlyList<string> Problems, bool Readable = true)
{
    /// <summary>The names in Have as they were written.</summary>
    public IReadOnlyList<string> Held { get; init; } = [];
}
