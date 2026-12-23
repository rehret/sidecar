using Sidecar.Core.Search;

namespace Sidecar.App.ViewModels.Search;

/// <summary>One thing that was found.</summary>
/// <param name="heading">The game, above the first of its rows.</param>
public sealed class SearchRowViewModel(SearchItem item, string? heading, string query)
{
    private const int LongestText = 150, BeforeMatch = 30;

    public SearchItem Item => item;
    public string? Heading => heading;
    public string Query => query;
    public string Where => item.Where;
    public bool HasWhere => item.Where.Length > 0;

    /// <summary>The text, or the part of a long one around what was searched for.</summary>
    public string Text { get; } = Around(item.Text, query);

    public string Kind => item.Kind switch
    {
        SearchKind.Picture => "Picture",
        SearchKind.WebPage or SearchKind.Page => "Web page",
        SearchKind.Table => "Table",
        SearchKind.Text => "Text",
        SearchKind.File => "File",
        SearchKind.Note => "Note",
        SearchKind.Journal => "Journal",
        SearchKind.Site => "Web page",
        _ => "List",
    };

    private static string Around(string text, string query)
    {
        if (text.Length <= LongestText) return text;
        var first = SearchIndex.WordsIn(query).Select(w => SearchIndex.PlaceOf(w, text)).Where(p => p >= 0).DefaultIfEmpty(0).Min();
        var start = first < LongestText - BeforeMatch ? 0 : first - BeforeMatch;
        var end = Math.Min(text.Length, start + LongestText);
        return (start > 0 ? "…" : "") + text[start..end] + (end < text.Length ? "…" : "");
    }
}
