using Sidecar.Core.Config;
using Sidecar.Core.Yaml;

namespace Sidecar.Core.Lists.Lookups;

/// <summary>terms.yaml in a game's folder: the pages that were kept for names.</summary>
public sealed class TermFile(string game)
{
    public const string Name = "terms.yaml";

    private string PathOf => Path.Combine(game, Name);

    public (IReadOnlyList<Term> Terms, IReadOnlyList<string> Problems) Load()
    {
        var problems = new List<string>();
        if (!File.Exists(PathOf)) return ([], problems);
        var terms = new List<Term>();
        foreach (var (item, label) in ListFiles.Items(ListFiles.Read(PathOf, problems, out _), "terms", "Name", problems))
        {
            var (name, url) = (ListFiles.Text(item, "name")?.Trim(), ListFiles.Text(item, "url")?.Trim());
            if (string.IsNullOrEmpty(name) || !GameLibrary.IsWebUrl(url)) problems.Add($"{Name}, {label.ToLowerInvariant()}: it needs a name, and a url that starts with http:// or https://.");
            else terms.Add(new Term(name, url!, ListFiles.Text(item, "site")?.Trim() is { Length: > 0 } site ? site : null));
        }
        return (terms, problems);
    }

    /// <summary>Keeps a page for a name.</summary>
    /// <param name="instead">The one it takes the place of. A name can have a page for each site it's looked up at.</param>
    public void Keep(Term term, Term? instead = null)
    {
        var (name, url) = (term.Name, term.Url);
        if (!GameLibrary.IsWebUrl(url)) throw new ArgumentException("An address starts with http:// or https://.");
        Edit(p =>
        {
            while (instead is not null && Find(p, instead) is var at and >= 0) p.Remove(["terms", at]);
            p.Append(["terms"], [new("name", Names.Clean(name)), new("url", url), .. term.Site is { } site ? [new KeyValuePair<string, object?>("site", site)] : Array.Empty<KeyValuePair<string, object?>>()]);
        });
    }

    public void Forget(string name)
    {
        if (File.Exists(PathOf)) Edit(p => { while (Find(p, name) is var at and >= 0) p.Remove(["terms", at]); });
    }

    public void Forget(Term term) => Edit(p => { while (Find(p, term) is var at and >= 0) p.Remove(["terms", at]); });

    /// <summary>Follows a need that got another name. A page the new name has already stays.</summary>
    public void Rename(string from, string to)
    {
        if (!File.Exists(PathOf)) return;
        Edit(p =>
        {
            var taken = !Names.Same(from, to) && Find(p, to) >= 0;
            foreach (var at in All(p, from).Reverse()) if (taken) p.Remove(["terms", at]); else p.Set(["terms", at, "name"], to);
        });
    }

    /// <summary>Writes which site each kept page is for, where that's something else now.</summary>
    /// <param name="siteOf">Null when its address shows it.</param>
    public void SetSites(Func<Term, string?> siteOf)
    {
        if (!File.Exists(PathOf)) return;
        Edit(p =>
        {
            if (p.Node(["terms"]) is not { Kind: YamlNodeKind.Sequence } list) return;
            foreach (var (item, at) in list.Items.Select((item, at) => (item, at)).ToList())
            {
                if (ListFiles.Text(item, "name")?.Trim() is not { Length: > 0 } name || ListFiles.Text(item, "url")?.Trim() is not { Length: > 0 } url) continue;
                var site = ListFiles.Text(item, "site")?.Trim() is { Length: > 0 } named ? named : null;
                if (siteOf(new Term(name, url, site)) is { } to && to != site) p.Set(["terms", at, "site"], to);
            }
        });
    }

    private void Edit(Action<YamlPatcher> edit)
    {
        if (!Directory.Exists(game)) throw new DirectoryNotFoundException("The game's folder no longer exists; nothing was changed.");
        YamlFile.Edit(PathOf, edit);
    }

    private static IReadOnlyList<int> All(YamlPatcher p, string name, Term? exactly = null) => p.Node(["terms"]) is { Kind: YamlNodeKind.Sequence } list
        ? list.Items.Select((item, at) => (item, at)).Where(i => ListFiles.Text(i.item, "name") is { } n && Names.Same(n, name) && (exactly is null || ListFiles.Text(i.item, "url")?.Trim() == exactly.Url && (ListFiles.Text(i.item, "site")?.Trim() ?? "") == (exactly.Site ?? ""))).Select(i => i.at).ToList() : [];

    /// <summary>The last one, which is the one that counts.</summary>
    private static int Find(YamlPatcher p, string name) => All(p, name) is [.., var last] ? last : -1;
    private static int Find(YamlPatcher p, Term term) => All(p, term.Name, term) is [.., var last] ? last : -1;
}
