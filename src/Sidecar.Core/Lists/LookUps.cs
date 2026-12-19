using System.Text.RegularExpressions;
using Sidecar.Core.Config;

namespace Sidecar.Core.Lists;

/// <summary>Finds pages by name: the ones that were kept, and the game's look-up address for the rest.</summary>
/// <param name="address">With {name} where the name goes. Null when the game has none.</param>
/// <param name="site">What the site is called, for links to it.</param>
public sealed partial class LookUps(string? address, IReadOnlyList<Term> terms, string? site = null)
{
    /// <summary>As many links of one form are enough to offer that form for the whole game.</summary>
    private const int Enough = 3;

    public bool HasAddress => address is not null;

    private Term? Kept(string name) => terms.FirstOrDefault(t => Names.Same(t.Name, name));

    /// <summary>The link for a name without one of its own.</summary>
    public ListLink? For(string name) => Kept(name) is { } term ? new ListLink(site ?? name, term.Url)
        : address is null ? null : new ListLink(site ?? name, address.Replace(LookupConfig.Place, Uri.EscapeDataString(name)));

    /// <summary>The name an address looks up, for one that has the game's form, also when it was typed before that was set up.</summary>
    public string? NameIn(string url)
    {
        if (address is null) return null;
        var parts = address.Split(LookupConfig.Place);
        if (url.Length <= parts[0].Length + parts[1].Length || !url.StartsWith(parts[0], StringComparison.OrdinalIgnoreCase) || !url.EndsWith(parts[1], StringComparison.OrdinalIgnoreCase)) return null;
        // As written: in a name they're escaped, and bare ones mean there's more to the address.
        var written = url[parts[0].Length..^parts[1].Length];
        return Decoded(written) is var name && string.IsNullOrWhiteSpace(name) || parts[1].Length == 0 && written.IndexOfAny(['/', '&', '#', '=']) >= 0 ? null : name;
    }

    private static string Decoded(string text) => Uri.UnescapeDataString(text.Replace('+', ' '));

    /// <summary>The links that count for something: those of its own, or else those others have for it, or else its name looked up.</summary>
    public IReadOnlyList<ListLink> Choose(string name, IEnumerable<ListLink> own, IEnumerable<ListLink> others)
    {
        var typed = own.ToList();
        if (typed.Where(l => NameIn(l.Url) is null).ToList() is { Count: > 0 } real) return real;
        if (others.Where(l => NameIn(l.Url) is null).DistinctBy(l => l.Url).ToList() is { Count: > 0 } borrowed) return borrowed;
        return typed.Count > 0 ? typed : For(name) is { } found ? [found] : [];
    }

    /// <summary>Where a link leads now. A page that's found by name is called by that name.</summary>
    public OpenedLink Open(ListLink link)
    {
        if (NameIn(link.Url) is { } name) return Kept(name) is { } term ? new OpenedLink(new ListLink(name, term.Url), KeptFor: term.Name) : new OpenedLink(link with { Title = name }, Ask: name);
        return terms.FirstOrDefault(t => t.Url == link.Url) is { } kept ? new OpenedLink(link with { Title = kept.Name }, KeptFor: kept.Name) : new OpenedLink(link);
    }

    /// <summary>The address that several links in the lists share but for the name, as one to look names up by. Null when there's none.</summary>
    public static string? Detect(IEnumerable<GameList> lists)
    {
        var forms = new List<(string Form, string Name)>();
        foreach (var entry in lists.SelectMany(l => l.Entries))
        {
            var titles = new[] { entry.Title, entry.LookupName, BeforeColon(entry.Title) };
            foreach (var link in entry.Links) forms.AddRange(Forms(link.Url, titles));
            foreach (var need in entry.Needs)
                foreach (var link in need.Links) forms.AddRange(Forms(link.Url, need.Part ? [need.Name, .. titles] : [need.Name]));
        }
        return forms.GroupBy(f => f.Form).Select(g => (g.Key, Count: g.Select(f => Names.Key(f.Name)).Distinct().Count())).Where(g => g.Count >= Enough && LookupConfig.IsUsable(g.Key))
            .OrderByDescending(g => g.Count).Select(g => g.Key).FirstOrDefault();
    }

    /// <summary>The address with the name's place open, for each name that's in it whole.</summary>
    private static IEnumerable<(string Form, string Name)> Forms(string url, IEnumerable<string> names)
    {
        foreach (var name in names.DistinctBy(Names.Key))
            foreach (var written in new[] { Uri.EscapeDataString(name), Uri.EscapeDataString(name).Replace("%20", "+"), name }.Distinct())
            {
                var at = url.LastIndexOf(written, StringComparison.OrdinalIgnoreCase);
                if (at < 0 || written.Length == 0) continue;
                var (before, after) = (url[..at], url[(at + written.Length)..]);
                // Whole: "Ash" in "/Dash" isn't a name, and in "/Ash_(Frame)" it's only some of one.
                if (before.Length > 0 && before[^1] is '/' or '=' or ':' && (after.Length == 0 || after[0] is '/' or '&' or '#' or '?')) yield return (before + LookupConfig.Place + after, name);
                break;
            }
    }

    /// <summary>"Dante: Infernal Symphony" is about Dante.</summary>
    public static string BeforeColon(string title) => Colon().Match(title) is { Success: true } m ? m.Groups[1].Value.Trim() : title;

    [GeneratedRegex(@"^([^:]*\S)\s*:\s")]
    private static partial Regex Colon();
}
