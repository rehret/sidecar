using Sidecar.Core.Yaml;

namespace Sidecar.Core.Reference;

/// <summary>One thing to look up: a file in the game's reference folder, or a web page.</summary>
/// <param name="Title">As the index has it, which may be nothing; see <see cref="Name"/>.</param>
/// <param name="File">The name of a file in the reference folder. With an address too, it's the file that counts.</param>
/// <param name="Url">A web page's address. Not an identity: one page may be there more than once.</param>
/// <param name="Source">Where a file came from.</param>
/// <param name="AddedText">The date as the index has it, which may not be one.</param>
public sealed record ReferenceItem(string Title, string? File, string? Url = null, string? Source = null, string AddedText = "")
{
    /// <summary>At most one for now; more are read, so a later version can offer them.</summary>
    public IReadOnlyList<string> Groups { get; init; } = [];

    /// <summary>False for a file that's in the folder but not in the index.</summary>
    public bool IsListed { get; init; } = true;

    /// <summary>The index has it, but its file is gone.</summary>
    public bool IsMissing { get; init; }

    /// <summary>A text with formatting to draw, unlike a plain one.</summary>
    public bool IsMarkdown => string.Equals(Path.GetExtension(File), ".md", StringComparison.OrdinalIgnoreCase);

    public DateOnly? Added => Day.Parse(AddedText);
    public ReferenceKind Kind => File is null ? ReferenceKind.Page : KindOf(File);
    public string Name => Title.Length > 0 ? Title : File is not null ? Path.GetFileNameWithoutExtension(File) : Uri.TryCreate(Url, UriKind.Absolute, out var url) ? url.Host : Url ?? "";

    public static ReferenceKind KindOf(string file) => Path.GetExtension(file).ToLowerInvariant() switch
    {
        ".png" or ".jpg" or ".jpeg" or ".webp" or ".gif" or ".bmp" => ReferenceKind.Picture,
        ".csv" => ReferenceKind.Table,
        ".md" or ".txt" => ReferenceKind.Text,
        _ => ReferenceKind.Other,
    };

    /// <summary>Says the same in the index. Whether its file is there now doesn't matter.</summary>
    public bool IsSameEntry(ReferenceItem other) =>
        (Title, File, Url, Source, AddedText, IsListed) == (other.Title, other.File, other.Url, other.Source, other.AddedText, other.IsListed) && Groups.SequenceEqual(other.Groups);

    public bool Equals(ReferenceItem? other) => other is not null && IsSameEntry(other) && IsMissing == other.IsMissing;
    public override int GetHashCode() => HashCode.Combine(Title, File, Url);
}
