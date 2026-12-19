namespace Sidecar.Core.Lists;

/// <summary>One playthrough's progress. Have is what the player holds now, by NeedRef.Key.</summary>
public sealed record Progress(
    string Name, IReadOnlyDictionary<string, int> Have, IReadOnlyList<EntryProgress> Entries,
    IReadOnlyList<string> Problems, bool Readable = true)
{
    /// <summary>The things in Have as they were written.</summary>
    public IReadOnlyList<NeedRef> Held { get; init; } = [];

    /// <summary>The day each thing in Have last went up, by the same keys, where it's known.</summary>
    public IReadOnlyDictionary<string, DateOnly> Dates { get; init; } = new Dictionary<string, DateOnly>();

    public int Of(NeedRef need) => Have.GetValueOrDefault(need.Key);
    public DateOnly? DateOf(NeedRef need) => Dates.TryGetValue(need.Key, out var day) ? day : null;
}
