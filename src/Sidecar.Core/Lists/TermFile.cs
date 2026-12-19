using Sidecar.Core.Config;
using Sidecar.Core.Yaml;

namespace Sidecar.Core.Lists;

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
            else terms.Add(new Term(name, url!));
        }
        return (terms.AsEnumerable().Reverse().DistinctBy(t => Names.Key(t.Name)).Reverse().ToList(), problems);
    }

    /// <summary>Keeps a page for a name, in the place of the one it had.</summary>
    public void Keep(string name, string url)
    {
        if (!GameLibrary.IsWebUrl(url)) throw new ArgumentException("An address starts with http:// or https://.");
        Edit(p =>
        {
            if (Find(p, name) is var at and >= 0) p.Set(["terms", at, "url"], url);
            else p.Append(["terms"], [new("name", Names.Clean(name)), new("url", url)]);
        });
    }

    public void Forget(string name)
    {
        if (File.Exists(PathOf)) Edit(p => { while (Find(p, name) is var at and >= 0) p.Remove(["terms", at]); });
    }

    /// <summary>Follows a need that got another name. A page the new name has already stays.</summary>
    public void Rename(string from, string to)
    {
        if (!File.Exists(PathOf)) return;
        Edit(p =>
        {
            if (Find(p, from) is not (var at and >= 0)) return;
            if (Names.Same(from, to) || Find(p, to) < 0) p.Set(["terms", at, "name"], to); else p.Remove(["terms", at]);
        });
    }

    private void Edit(Action<YamlPatcher> edit)
    {
        if (!Directory.Exists(game)) throw new DirectoryNotFoundException("The game's folder no longer exists; nothing was changed.");
        YamlFile.Edit(PathOf, edit);
    }

    /// <summary>The last one, which is the one that counts.</summary>
    private static int Find(YamlPatcher p, string name) => p.Node(["terms"]) is { Kind: YamlNodeKind.Sequence } list
        ? list.Items.ToList().FindLastIndex(i => ListFiles.Text(i, "name") is { } n && Names.Same(n, name)) : -1;
}
