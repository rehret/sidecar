namespace Sidecar.Core.Sharing;

/// <summary>One thing that can be shared or brought in: a page, a list, a reference item, an extension...</summary>
/// <param name="Key">Tells it apart from the others of its kind, in the game or file it came from.</param>
/// <param name="Label">What the dialog calls it.</param>
public sealed record ShareItem(SharePartKind Kind, string Key, string Label)
{
    /// <summary>When bringing it in: the game already has it, so there's nothing to add.</summary>
    public bool IsAlreadyHere { get; init; }
}
