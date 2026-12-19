namespace Sidecar.Core.Search;

/// <summary>Something that can be found.</summary>
/// <param name="Text">What it says.</param>
/// <param name="Context">What it's part of. Typed words may match here too, but not all of them: then it's the whole that was meant.</param>
/// <param name="Where">The context in words, such as "A row in Key locations".</param>
public sealed record SearchItem(string Game, SearchKind Kind, string Text, string Context, string Where)
{
    /// <summary>The file it's in: a path for a note, a file name for reference material and lists.</summary>
    public string? File { get; init; }
    public string? Url { get; init; }
    /// <summary>The entry's title in a list.</summary>
    public string? Entry { get; init; }
    /// <summary>The row in a table or the line in a text, from 0.</summary>
    public int? At { get; init; }
    /// <summary>A thing with a name of its own, rather than a line or a row of one.</summary>
    public bool IsWhole { get; init; } = true;
}
