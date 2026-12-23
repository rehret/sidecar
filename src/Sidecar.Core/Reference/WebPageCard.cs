namespace Sidecar.Core.Reference;

/// <summary>A web page.</summary>
/// <param name="Url">Its address. Not an identity: one page may be there more than once.</param>
public sealed record WebPageCard(string Title, string Url, string AddedText = "") : ReferenceItem(Title, AddedText)
{
    /// <summary>What was highlighted on the page.</summary>
    public string? Text { get; init; }

    public override ReferenceKind Kind => ReferenceKind.Page;

    public override string Location => Url;

    public override string Name => Title.Length > 0 ? Title : Uri.TryCreate(Url, UriKind.Absolute, out var address) ? address.Host : Url;

    protected override bool HasSameOwnParts(ReferenceItem other) =>
        other is WebPageCard page && (Url, Text) == (page.Url, page.Text);

    public bool Equals(WebPageCard? other) => other is not null && IsSameEntry(other);

    public override int GetHashCode() => HashCode.Combine(Title, Url);
}
