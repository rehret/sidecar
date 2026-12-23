using Sidecar.Core.Config;
using Sidecar.Core.IO;

namespace Sidecar.Core.Lists.Lookups;

/// <summary>The sites a game's names are looked up at, with what they're called: pages kept for a site go by its name.</summary>
public static class LookupSites
{
    /// <summary>The sites with a name each that no other has. One without a name gets one made from its address.</summary>
    public static IReadOnlyList<LookupConfig> Named(IReadOnlyList<LookupConfig> sites)
    {
        var named = new List<LookupConfig>();
        foreach (var site in sites)
        {
            // A name that was given goes before one that's made up here.
            var isGiven = !string.IsNullOrWhiteSpace(site.Name);
            bool IsTaken(string name) => named.Any(n => Names.Same(n.Name, name)) || !isGiven && sites.Any(s => Names.Same(s.Name, name));
            var name = isGiven ? site.Name : NameFor(site.Url);
            named.Add(new LookupConfig { Name = IsTaken(name) ? Free(HostOf(site.Url), IsTaken) : name, Url = site.Url });
        }
        return named;
    }

    /// <summary>What to call links to a site when nothing else is said.</summary>
    public static string NameFor(string url) => !Uri.TryCreate(LookupConfig.Sample(url), UriKind.Absolute, out var site) ? ""
        : site.Host.Contains("wiki", StringComparison.OrdinalIgnoreCase) ? "Wiki" : LinkLabel.Short(site.GetLeftPart(UriPartial.Authority), "");

    public static string HostOf(string url) => Uri.TryCreate(LookupConfig.Sample(url), UriKind.Absolute, out var site) ? LinkLabel.Short(site.GetLeftPart(UriPartial.Authority), "") : "";

    /// <summary>Changes the sites, the main one first. Pages that were kept for a site stay with it.</summary>
    /// <param name="now">The ones the game has, as its file has them.</param>
    /// <param name="sites">What they should be. One without a name keeps the one it has, or gets one.</param>
    /// <param name="was">For each of them, its place in <paramref name="now"/>. Null for a new one.</param>
    public static void Change(GameEditor editor, GameEntry game, IReadOnlyList<LookupConfig> now, IReadOnlyList<LookupConfig> sites, IReadOnlyList<int?> was)
    {
        var kept = GameLibrary.LoadGame(game.FolderPath) is ReadableGame read ? read.Config.Lookup : [];
        if (!kept.Select(Shown).SequenceEqual(now.Select(Shown))) throw new GameChangedException();
        var known = Usable(now);   // by the names their links have, which kept pages go by
        sites = sites.Select((s, i) => new LookupConfig { Url = s.Url.Trim(), Name = s.Name.Trim() is { Length: > 0 } given ? given : was[i] is { } at ? known[at].Name : "" }).ToList();
        if (sites.Where(s => s.Name.Length > 0).GroupBy(s => Names.Key(s.Name)).FirstOrDefault(g => g.Count() > 1) is { } twice)
            throw new ArgumentException($"Two sites are called \"{twice.First().Name}\". Give each a name of its own.");
        sites = Named(sites);

        // Both files change or neither does.
        GameFiles.Change(game.FolderPath, () =>
        {
            editor.SetLookups(game.FolderName, sites, now, was);
            new TermFile(game.FolderPath).SetSites(SitesOfTerms(known, sites, was));
        });
    }

    /// <summary>Which site each kept page has to name, to stay with the one it's for.</summary>
    private static Func<Term, string?> SitesOfTerms(IReadOnlyList<LookupConfig> known, IReadOnlyList<LookupConfig> sites, IReadOnlyList<int?> was)
    {
        static LookUps Of(IReadOnlyList<LookupConfig> all) => new(all.Where(s => LookupConfig.IsUsable(s.Url)).ToList(), []);
        var (before, after) = (Of(known), Of(sites));
        return term =>
        {
            if (before.SiteOf(term).Site is not { } of)
                // Its site was removed before. When that's back, so is the page.
                return term.Site is { } gone && !sites.Any(s => Names.Same(s.Name, gone)) && sites.Where((s, i) => was[i] is null && Names.Same(HostOf(s.Url), gone)).FirstOrDefault() is { } back ? back.Name : term.Site;
            var at = known.TakeWhile(k => !ReferenceEquals(k, of)).Count();
            var to = was.TakeWhile(w => w != at).Count();
            // The pages of a site that goes are put under its host, so another site with its name doesn't get them.
            if (to == was.Count) return Free(HostOf(of.Url), name => sites.Concat(known.Where(k => !ReferenceEquals(k, of))).Any(s => Names.Same(s.Name, name)));
            return term.Site is null && after.SiteOf(term) is (var its, false) && ReferenceEquals(its, sites[to]) ? null : sites[to].Name;
        };
    }

    /// <summary>All the sites, where the ones that work have the names their links go by. One that doesn't has no links, so it has no say in that.</summary>
    public static IReadOnlyList<LookupConfig> Usable(IReadOnlyList<LookupConfig> sites)
    {
        var names = new Queue<LookupConfig>(Named(sites.Where(s => LookupConfig.IsUsable(s.Url)).ToList()));
        return sites.Select(s => LookupConfig.IsUsable(s.Url) ? names.Dequeue() : s).ToList();
    }

    private static (string, string) Shown(LookupConfig site) => (site.Name, site.Url);

    private static string Free(string name, Func<string, bool> isTaken)
    {
        var free = name;
        for (var i = 2; isTaken(free); i++) free = $"{name} {i}";
        return free;
    }
}
