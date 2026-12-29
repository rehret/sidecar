namespace Sidecar.Core.Sharing;

/// <summary>A kind of thing in the checkbox tree, with what it holds.</summary>
/// <param name="ShowsItems">The dialog gives each item its own checkbox: lists, reference items and extensions.</param>
public sealed record SharePart(SharePartKind Kind, IReadOnlyList<ShareItem> Items, bool ShowsItems)
{
    public string Label => Kind switch
    {
        SharePartKind.Pages => "Pages",
        SharePartKind.Lookups => "Look-up sites",
        SharePartKind.Pictures => "Icon and picture",
        SharePartKind.Lists => "Lists",
        SharePartKind.Terms => "Names kept for look-ups",
        SharePartKind.Reference => "Reference",
        SharePartKind.Notes => "Notes",
        SharePartKind.Extensions => "Browser extensions",
        _ => Kind.ToString(),
    };

    /// <summary>Everything in it is there already.</summary>
    public bool IsAlreadyHere => Items.All(i => i.IsAlreadyHere);

    /// <summary>Starts ticked: the game's setup does, notes don't.</summary>
    public bool StartsChosen => Kind != SharePartKind.Notes;
}
