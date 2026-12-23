namespace Sidecar.Core.Reference;

/// <summary>A file in the game's reference folder.</summary>
/// <param name="File">Its name in the reference folder.</param>
/// <param name="Source">Where it came from.</param>
public sealed record FileCard(string Title, string File, string? Source = null, string AddedText = "") : ReferenceItem(Title, AddedText)
{
    /// <summary>False for a file that's in the folder but not in the index.</summary>
    public bool IsListed { get; init; } = true;

    /// <summary>The index has it, but its file is gone.</summary>
    public bool IsMissing { get; init; }

    /// <summary>A text with formatting to draw, unlike a plain one.</summary>
    public bool IsMarkdown => string.Equals(Path.GetExtension(File), ".md", StringComparison.OrdinalIgnoreCase);

    public override ReferenceKind Kind => KindOf(File);

    public override string Location => File;

    public override string Name => Title.Length > 0 ? Title : Path.GetFileNameWithoutExtension(File);

    protected override bool HasSameOwnParts(ReferenceItem other) =>
        other is FileCard file && (File, Source, IsListed) == (file.File, file.Source, file.IsListed);

    public bool Equals(FileCard? other) => other is not null && IsSameEntry(other) && IsMissing == other.IsMissing;

    public override int GetHashCode() => HashCode.Combine(Title, File);
}
