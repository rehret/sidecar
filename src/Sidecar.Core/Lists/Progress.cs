namespace Sidecar.Core.Lists;

/// <summary>One playthrough's progress. Have is what the player holds now.</summary>
public sealed record Progress(
    string Name, IReadOnlyDictionary<string, int> Have, IReadOnlyList<EntryProgress> Entries,
    IReadOnlyList<string> Problems, bool Readable = true)
{
    /// <summary>The names in Have as they were written.</summary>
    public IReadOnlyList<string> Held { get; init; } = [];

    /// <summary>The day each thing in Have last went up, by the same keys, where it's known.</summary>
    public IReadOnlyDictionary<string, DateOnly> Dates { get; init; } = new Dictionary<string, DateOnly>();

    public DateOnly? DateOf(string name) => Dates.TryGetValue(Names.Key(name), out var day) ? day : null;
}
