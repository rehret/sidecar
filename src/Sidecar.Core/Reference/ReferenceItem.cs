using Sidecar.Core.Yaml;

namespace Sidecar.Core.Reference;

/// <summary>One thing to look up: a <see cref="FileCard"/> or a <see cref="WebPageCard"/>. What every card has.</summary>
/// <param name="Title">As the index has it, which may be nothing; see <see cref="Name"/>.</param>
/// <param name="AddedText">The date as the index has it, which may not be one.</param>
public abstract record ReferenceItem(string Title, string AddedText = "")
{
    /// <summary>At most one for now; more are read, so a later version can offer them.</summary>
    public IReadOnlyList<string> Groups { get; init; } = [];

    /// <summary>What narrows the cards further than their group does. Any number, in the order they were given.</summary>
    public IReadOnlyList<string> Tags { get; init; } = [];

    /// <summary>What other things refer to it by. Only there once something does, and never changed after.</summary>
    public string? Id { get; init; }

    /// <summary>The ids of items that are part of this one.</summary>
    public IReadOnlyList<string> Includes { get; init; } = [];

    /// <summary>What the player wrote about it.</summary>
    public string? Notes { get; init; }

    /// <summary>A file in the pictures folder, or <see cref="NoPicture"/>. Null leaves it to Sidecar.</summary>
    public string? Picture { get; init; }

    public const string NoPicture = "none";

    public DateOnly? Added => Day.Parse(AddedText);

    public abstract ReferenceKind Kind { get; }

    /// <summary>The title, or what the card is when it has none.</summary>
    public abstract string Name { get; }

    /// <summary>Where it is: a file's name in the reference folder, or a page's address.</summary>
    public abstract string Location { get; }

    public static ReferenceKind KindOf(string file) => Path.GetExtension(file).ToLowerInvariant() switch
    {
        ".png" or ".jpg" or ".jpeg" or ".webp" or ".gif" or ".bmp" => ReferenceKind.Picture,
        ".csv" => ReferenceKind.Table,
        ".md" or ".txt" => ReferenceKind.Text,
        _ => ReferenceKind.Other,
    };

    /// <summary>Says the same in the index. Whether its file is there now doesn't matter.</summary>
    public bool IsSameEntry(ReferenceItem other)
    {
        if (!HasSameOwnParts(other)) return false;
        if ((Title, AddedText, Id, Notes, Picture) != (other.Title, other.AddedText, other.Id, other.Notes, other.Picture)) return false;
        return Groups.SequenceEqual(other.Groups) && Tags.SequenceEqual(other.Tags) && Includes.SequenceEqual(other.Includes);
    }

    /// <summary>Whether the other is the same kind of card, and what only that kind has is the same.</summary>
    protected abstract bool HasSameOwnParts(ReferenceItem other);
}
