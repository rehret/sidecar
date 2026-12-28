using System.Text.RegularExpressions;
using Sidecar.Core.Config;
using Sidecar.Core.Lists.Goals;

namespace Sidecar.Core.Lists.Lookups;

/// <summary>Finds pages by name, at each site a game looks names up at. A page that was kept for a name takes the place of what the site would find.</summary>
/// <param name="sites">The first is the main one. Each has a name of its own.</param>
public sealed partial class LookUps(IReadOnlyList<LookupConfig> sites, IReadOnlyList<Term> terms)
{
    /// <summary>As many links of one form are enough to offer that form for the whole game.</summary>
    private const int Enough = 3;

    public bool HasAddress => sites.Count > 0;

    /// <summary>The site a kept page stands in for: the one it names, else its own, else, as a guess, the main one. Null when the one it names is gone.</summary>
    internal (LookupConfig? Site, bool IsGuess) SiteOf(Term term)
    {
        if (term.Site is { } named) return sites.FirstOrDefault(s => Names.Same(s.Name, named)) is { } own ? (own, false) : (null, true);
        return sites.FirstOrDefault(s => s.IsAt(term.Url)) is { } at ? (at, false) : (sites.FirstOrDefault(), true);
    }

    private Term? Kept(string name, LookupConfig? site) =>
        terms.Where(t => Names.Same(t.Name, name)).Reverse().Select(t => (Term: t, Of: SiteOf(t))).Where(t => t.Of.Site == site).OrderBy(t => t.Of.IsGuess).FirstOrDefault().Term;

    /// <summary>The page kept for a name in the place of what a site finds.</summary>
    public Term? Kept(string name, string? site) => Kept(name, sites.FirstOrDefault(s => Names.Same(s.Name, site ?? "")) ?? sites.FirstOrDefault());

    /// <summary>A page to keep for a name. It says which site it's for when that doesn't show from its address.</summary>
    public Term TermFor(string name, string? site, string url)
    {
        var at = sites.FirstOrDefault(s => Names.Same(s.Name, site ?? "")) ?? sites.FirstOrDefault();
        var term = new Term(name, url);
        return at is null || SiteOf(term) == (at, false) ? term : term with { Site = at.Name };
    }

    /// <summary>Where a name leads at each site.</summary>
    private IEnumerable<(LookupConfig? Site, ListLink Link)> All(string name) => sites.Count == 0
        ? Kept(name, (LookupConfig?)null) is { } term ? [(null, new ListLink(name, term.Url) { Found = (name, null) })] : []
        : sites.Select(s => ((LookupConfig?)s, new ListLink(s.Name, Kept(name, s)?.Url ?? LookupConfig.For(s.Url, name)) { Found = (name, s.Name) }));

    /// <summary>A name's page at each site.</summary>
    public IReadOnlyList<ListLink> AtSites(string name) => sites.Count == 0 ? [] : All(name).Select(f => f.Link).ToList();

    /// <summary>Only for addresses that hold the name itself: one that was rewritten, such as "some_name", can't be read back.</summary>
    private (string Name, LookupConfig Site)? Match(string url)
    {
        foreach (var site in sites)
        {
            var parts = site.Url.Split(LookupConfig.Place);
            if (parts.Length != 2) continue;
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
        if (link.Found is var (found, at)) return new OpenedLink(new ListLink(found, link.Url), found, at);
        return Match(link.Url) is var (name, site) ? new OpenedLink(new ListLink(name, Kept(name, site)?.Url ?? link.Url), name, site.Name) : new OpenedLink(link);
    }

    /// <summary>The form of an address that has a name in it: what a search for it led to, or its own page.</summary>
    public static AddressForm FormOf(string url, string name)
    {
        name = name.Trim();
        if (name.Length == 0) return new AddressForm(null, false);
        if (Forms(url, [name]).Select(f => f.Form).Concat(LookupConfig.Ways(name).SelectMany(w => FormsWith(url, w.Text, w.Place, w.Match))).FirstOrDefault(LookupConfig.IsUsable) is not { } form) return new AddressForm(null, false);
        // What a search is sent is written the same way everywhere, but a page's own address isn't.
        var place = form.IndexOf('{');
        var isSent = form[place - 1] == '=' || form.IndexOf('?') is >= 0 and var query && query < place;
        return isSent || LookupConfig.HasSeveralWords(name) ? new AddressForm(form, false) : new AddressForm(null, true);
    }

    /// <summary>Whether a part of an address's path is a number, or ends in one after a "=", which often stands for one page.</summary>
    public static bool HasNumber(string form) => Number().IsMatch(form.Split('?', '#')[0]);

    [GeneratedRegex(@"(?<!/)/(?!/)([^/]*=)?\d+(?=/|$)")]
    private static partial Regex Number();

    /// <summary>The address that several links in the lists share but for the name, as one to look names up by. Null when there's none.</summary>
    public static string? Detect(IEnumerable<GoalListDefinition> lists)
    {
        var forms = new List<(string Form, string Name)>();
        foreach (var entry in lists.SelectMany(l => l.Goals))
        {
            var titles = new[] { entry.Title, entry.LookupName, BeforeColon(entry.Title) };
            foreach (var link in entry.Links) forms.AddRange(Forms(link.Url, titles));
            foreach (var need in entry.Needs)
                foreach (var link in need.Links) forms.AddRange(Forms(link.Url, need.GoalSpecific ? [need.Name, .. titles] : [need.Name]));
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
                if (written.Length == 0 || !url.Contains(written, StringComparison.OrdinalIgnoreCase)) continue;
                foreach (var form in FormsWith(url, written, LookupConfig.Place, StringComparison.OrdinalIgnoreCase)) yield return (form, name);
                break;
            }
    }

    private static IEnumerable<string> FormsWith(string url, string written, string place, StringComparison match)
    {
        var at = written.Length == 0 ? -1 : url.LastIndexOf(written, match);
        if (at < 0) yield break;
        var (before, after) = (url[..at], url[(at + written.Length)..]);
        // Whole: "Ash" in "/Dash" isn't a name, and in "/Ash_(Frame)" it's only some of one.
        var isBare = before.Length > 0 && before[^1] is '/' or '=' or ':' && (after.Length == 0 || after[0] is '/' or '&' or '#' or '?');
        if (isBare || IsWrapped(before, after)) yield return before + place + after;
    }

    /// <summary>Marks a search can put around a name, as in "?f=12(Ice Breaker)", as typed and as escaped.</summary>
    private static readonly (string Open, string Close)[] Wrappers =
        [("(", ")"), ("%28", "%29"), ("[", "]"), ("%5B", "%5D"), ("\"", "\""), ("%22", "%22")];

    /// <summary>Whether a name sits between a pair of marks, such as brackets or quotes, in the query, where a search puts it.</summary>
    private static bool IsWrapped(string before, string after) =>
        before.Contains('?') && Wrappers.Any(w => before.EndsWith(w.Open, StringComparison.OrdinalIgnoreCase) && after.StartsWith(w.Close, StringComparison.OrdinalIgnoreCase));

    /// <summary>"Dante: Infernal Symphony" is about Dante.</summary>
    public static string BeforeColon(string title) => Colon().Match(title) is { Success: true } m ? m.Groups[1].Value.Trim() : title;

    [GeneratedRegex(@"^([^:]*\S)\s*:\s")]
    private static partial Regex Colon();
}
