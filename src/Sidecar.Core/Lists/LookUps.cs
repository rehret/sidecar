using System.Text.RegularExpressions;
using Sidecar.Core.Config;

namespace Sidecar.Core.Lists;

/// <summary>Finds pages by name, at each site a game looks names up at. A page that was kept for a name takes the place of what the site would find.</summary>
/// <param name="sites">The first is the main one. Each has a name of its own.</param>
public sealed partial class LookUps(IReadOnlyList<LookupConfig> sites, IReadOnlyList<Term> terms)
{
    /// <summary>As many links of one form are enough to offer that form for the whole game.</summary>
    private const int Enough = 3;

    public bool HasAddress => sites.Count > 0;

    /// <summary>The site a kept page stands in for: the one it names, else its own, else the main one.</summary>
    private LookupConfig? SiteOf(Term term) => (term.Site is { } named ? sites.FirstOrDefault(s => Names.Same(s.Name, named)) : null)
        ?? sites.FirstOrDefault(s => s.IsAt(term.Url)) ?? sites.FirstOrDefault();

    private Term? Kept(string name, LookupConfig? site) => terms.LastOrDefault(t => Names.Same(t.Name, name) && SiteOf(t) == site);

    /// <summary>The page kept for a name in the place of what a site finds.</summary>
    public Term? Kept(string name, string? site) => Kept(name, sites.FirstOrDefault(s => Names.Same(s.Name, site ?? "")) ?? sites.FirstOrDefault());

    /// <summary>Where a name leads at each site.</summary>
    private IEnumerable<(LookupConfig? Site, ListLink Link)> All(string name) => sites.Count == 0
        ? Kept(name, (LookupConfig?)null) is { } term ? [(null, new ListLink(name, term.Url))] : []
        : sites.Select(s => ((LookupConfig?)s, new ListLink(s.Name, Kept(name, s)?.Url ?? s.Url.Replace(LookupConfig.Place, Uri.EscapeDataString(name)))));

    private (string Name, LookupConfig Site)? Match(string url)
    {
        foreach (var site in sites)
        {
            var parts = site.Url.Split(LookupConfig.Place);
            if (url.Length <= parts[0].Length + parts[1].Length || !url.StartsWith(parts[0], StringComparison.OrdinalIgnoreCase) || !url.EndsWith(parts[1], StringComparison.OrdinalIgnoreCase)) continue;
            // As written: in a name they're escaped, and bare ones mean there's more to the address.
            var written = url[parts[0].Length..^parts[1].Length];
            if (Decoded(written) is var name && !string.IsNullOrWhiteSpace(name) && (parts[1].Length > 0 || written.IndexOfAny(['/', '&', '#', '=']) < 0)) return (name, site);
        }
        return null;
    }

    /// <summary>The name an address looks up, for one that has the form of one of the sites, also when it was typed before that was set up.</summary>
    public string? NameIn(string url) => Match(url)?.Name;

    private static string Decoded(string text) => Uri.UnescapeDataString(text.Replace('+', ' '));

    /// <summary>The links that count for something: its own, or else those others have for it, and then its name at every site that isn't among them.</summary>
    public IReadOnlyList<ListLink> Choose(string name, IEnumerable<ListLink> own, IEnumerable<ListLink> others)
    {
        var typed = own.ToLookup(l => NameIn(l.Url) is null);
        var links = (typed[true].Any() ? typed[true] : others.Where(l => NameIn(l.Url) is null).DistinctBy(l => l.Url)).ToList();
        links.AddRange(typed[false].Where(l => !links.Any(o => Match(l.Url)!.Value.Site.IsAt(o.Url))).ToList());
        links.AddRange(All(name).Where(f => !links.Any(l => l.Url == f.Link.Url || f.Site?.IsAt(l.Url) == true)).Select(f => f.Link).ToList());
        return links;
    }

    /// <summary>Where a link leads now. A page that's found by name is called by that name.</summary>
    public OpenedLink Open(ListLink link)
    {
        if (Match(link.Url) is var (name, site)) return new OpenedLink(new ListLink(name, Kept(name, site)?.Url ?? link.Url), name, site.Name);
        return terms.FirstOrDefault(t => t.Url == link.Url) is { } kept ? new OpenedLink(link with { Title = kept.Name }, kept.Name, SiteOf(kept)?.Name) : new OpenedLink(link);
    }

    /// <summary>The form of an address that a search for some text led to. Null when the text isn't in it.</summary>
    public static string? FormOf(string url, string text) => string.IsNullOrWhiteSpace(text) ? null : Forms(url, [text.Trim()]).Select(f => f.Form).FirstOrDefault(LookupConfig.IsUsable);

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
