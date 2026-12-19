using Sidecar.Core.Config;
using Sidecar.Core.IO;

namespace Sidecar.Core.Lists;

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
        var known = Usable(now);   // by the names their links have, which kept pages go by
        sites = sites.Select((s, i) => new LookupConfig { Url = s.Url.Trim(), Name = s.Name.Trim() is { Length: > 0 } given ? given : was[i] is { } at ? known[at].Name : "" }).ToList();
        if (sites.Where(s => s.Name.Length > 0).GroupBy(s => Names.Key(s.Name)).FirstOrDefault(g => g.Count() > 1) is { } twice)
            throw new ArgumentException($"Two sites are called \"{twice.First().Name}\". Give each a name of its own.");
        sites = Named(sites);

        var renamed = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        for (var i = 0; i < sites.Count; i++)
            if (was[i] is { } at && LookupConfig.IsUsable(known[at].Url) && known[at].Name != sites[i].Name) renamed.TryAdd(known[at].Name, sites[i].Name);
        // A site that's gone leaves its pages behind. They mustn't count for one that has its name now.
        foreach (var gone in known.Where((k, at) => !was.Contains(at) && sites.Any(s => Names.Same(s.Name, k.Name)) && !renamed.ContainsKey(k.Name)))
            renamed[gone.Name] = Free(HostOf(gone.Url), name => sites.Concat(known).Any(s => Names.Same(s.Name, name)));
        // Both files change or neither does.
        GameFiles.Change(game.FolderPath, () =>
        {
            editor.SetLookups(game.FolderName, sites, now, was);
            new TermFile(game.FolderPath).RenameSites(renamed);
        });
    }

    /// <summary>All the sites, where the ones that work have the names their links go by. One that doesn't has no links, so it has no say in that.</summary>
    public static IReadOnlyList<LookupConfig> Usable(IReadOnlyList<LookupConfig> sites)
    {
        var names = new Queue<LookupConfig>(Named(sites.Where(s => LookupConfig.IsUsable(s.Url)).ToList()));
        return sites.Select(s => LookupConfig.IsUsable(s.Url) ? names.Dequeue() : s).ToList();
    }

    private static string Free(string name, Func<string, bool> isTaken)
    {
        var free = name;
        for (var i = 2; isTaken(free); i++) free = $"{name} {i}";
        return free;
    }
}
