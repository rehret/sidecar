using System.Globalization;
using Sidecar.Core.Config;
using Sidecar.Core.IO;
using Sidecar.Core.Lists.Goals;
using Sidecar.Core.Lists.Needs;
using Sidecar.Core.Lists.Tracking;
using Sidecar.Core.Yaml;

namespace Sidecar.Core.Lists;

/// <summary>
/// Finds and reads a game's lists and progress:
///   lists/&lt;file&gt;.yaml                          used by every playthrough
///   playthroughs/&lt;folder&gt;/lists/&lt;file&gt;.yaml    that playthrough's own; takes the place of a shared one with the same file name
///   playthroughs/&lt;folder&gt;/progress.yaml        what's had and done
/// A mistake in one item is reported and the rest still loads.
/// </summary>
public static class ListFiles
{
    public const string ListsFolder = "lists", PlaythroughsFolder = "playthroughs", ProgressFile = "progress.yaml", Extension = ".yaml";

    /// <summary>The playthrough every game has, whether or not its folder exists yet.</summary>
    public const string MainPlaythrough = "main";

    public static string SharedLists(string game) => Path.Combine(game, ListsFolder);
    public static string PlaythroughPath(string game, string playthrough) => Path.Combine(game, PlaythroughsFolder, playthrough);
    public static string OwnLists(string game, string playthrough) => Path.Combine(PlaythroughPath(game, playthrough), ListsFolder);
    public static string ProgressPath(string game, string playthrough) => Path.Combine(PlaythroughPath(game, playthrough), ProgressFile);

    public static IReadOnlyList<PlaythroughFolder> Playthroughs(string game)
    {
        var root = Path.Combine(game, PlaythroughsFolder);
        var folders = Directory.Exists(root) ? Directory.EnumerateDirectories(root).Select(d => Path.GetFileName(d)!).ToList() : [];
        if (!folders.Contains(MainPlaythrough, StringComparer.OrdinalIgnoreCase) && folders.Count == 0) folders.Add(MainPlaythrough);
        return folders.Select(f => new PlaythroughFolder(f, LoadProgress(game, f).Name))
            .OrderBy(p => p.Name, StringComparer.CurrentCultureIgnoreCase).ToList();
    }

    public static IReadOnlyList<GoalListDefinition> Lists(string game, string playthrough)
    {
        var own = Files(OwnLists(game, playthrough)).Select(p => LoadList(p, shared: false)).ToList();
        var shared = Files(SharedLists(game)).Select(p => LoadList(p, shared: true))
            .Where(s => !own.Any(o => string.Equals(o.File, s.File, StringComparison.OrdinalIgnoreCase)));
        return own.Concat(shared).OrderBy(l => l.Name, StringComparer.CurrentCultureIgnoreCase).ToList();
    }

    /// <summary>Every list in the game: the shared ones, and each playthrough's own.</summary>
    public static IReadOnlyList<GoalListDefinition> AllLists(string game) =>
        Files(SharedLists(game)).Select(p => LoadList(p, shared: true))
            .Concat(Playthroughs(game).SelectMany(t => Files(OwnLists(game, t.Folder))).Select(p => LoadList(p, shared: false))).ToList();

    private static IEnumerable<string> Files(string folder) =>
        Directory.Exists(folder)
            ? Directory.EnumerateFiles(folder, "*" + Extension).Where(p => string.Equals(Path.GetExtension(p), Extension, StringComparison.OrdinalIgnoreCase))
            : [];

    public static GoalListDefinition LoadList(string path, bool shared)
    {
        var file = Path.GetFileNameWithoutExtension(path);
        var problems = new List<string>();
        var root = Read(path, problems, out var readable);
        var entries = new List<GoalDefinition>();
        var seen = new HashSet<string>();
        foreach (var (item, label) in Items(root, "entries", "Entry", problems))
        {
            var title = Text(item, "title");
            if (string.IsNullOrWhiteSpace(title)) { problems.Add($"{label} has no title."); continue; }
            if (!seen.Add(Names.Key(title))) { problems.Add($"{label}: there's already an entry called \"{title}\"."); continue; }
            var needs = new List<Requirement>();
            foreach (var (need, needLabel) in Items(item, "needs", $"\"{title}\", need", problems))
            {
                // A plain name is enough for something that's kept and needed once.
                var name = need.Kind == YamlNodeKind.Scalar ? need.Value : Text(need, "name");
                if (string.IsNullOrWhiteSpace(name)) { problems.Add($"{needLabel} has no name."); continue; }
                needs.Add(new Requirement(name.Trim(), Amount(need, name, problems), Flag(need, "usedUp"), Links(need, $"\"{name}\"", problems)) { GoalSpecific = Flag(need, "part"), Optional = Flag(need, "nice") });
            }
            entries.Add(new GoalDefinition(title.Trim(), Links(item, $"\"{title}\"", problems), Text(item, "notes") ?? "", needs)
            {
                List = file,
                Card = Filled(item, "card"),
                Lookup = Filled(item, "lookup"),
                Includes = Strings(item, "includes", $"\"{title}\", included entry", problems),
            });
        }
        var listName = Text(root, "name");
        return new GoalListDefinition(file, path, string.IsNullOrWhiteSpace(listName) ? file : listName.Trim(), shared, entries, problems, readable);
    }

    public static Progress LoadProgress(string game, string playthrough)
    {
        var path = ProgressPath(game, playthrough);
        var fallback = string.Equals(playthrough, MainPlaythrough, StringComparison.OrdinalIgnoreCase) ? "Main" : playthrough;
        if (!File.Exists(path)) return new Progress(fallback, new Dictionary<string, int>(), [], []);
        var problems = new List<string>();
        var root = Read(path, problems, out var readable);
        var have = new Dictionary<string, int>();
        var held = new List<ItemKey>();
        var dates = new Dictionary<string, DateOnly>();
        foreach (var (item, label) in Items(root, "have", "Have", problems))
        {
            var name = item.Kind == YamlNodeKind.Scalar ? item.Value : Text(item, "name");
            if (string.IsNullOrWhiteSpace(name)) { problems.Add($"{label} has no name."); continue; }
            if (Amount(item, name, problems, out var broken) is var amount && broken) continue;
            if (amount == 0) continue;
            if ((Filled(item, "list"), Filled(item, "goal")) is var (list, goal) && list is null != goal is null) { problems.Add($"\"{name}\": a part needs both a list and a goal."); continue; }
            var need = new ItemKey(name.Trim(), list, goal);
            if (!have.ContainsKey(need.Key)) held.Add(need);
            have[need.Key] = amount ?? 1;
            if (Date(item, name, problems) is { } day) dates[need.Key] = day; else dates.Remove(need.Key);
        }
        var entries = new List<GoalProgress>();
        foreach (var (item, label) in Items(root, "entries", "Entry", problems))
        {
            var (list, title) = (Text(item, "list"), Text(item, "title"));
            if (string.IsNullOrWhiteSpace(list) || string.IsNullOrWhiteSpace(title)) { problems.Add($"{label} needs a list and a title."); continue; }
            var placeText = Text(item, "place")?.Trim();
            GoalPlace? place = placeText?.ToLowerInvariant() switch
            {
                "working" => GoalPlace.Working,
                "later" => GoalPlace.Later,
                "finished" => GoalPlace.Finished,
                _ => null,
            };
            // Counted as having no record, which is worked on, but left as written.
            if (place is null) problems.Add(string.IsNullOrEmpty(placeText) ? $"\"{title.Trim()}\" has no place. It can be working, later or finished."
                : $"\"{title.Trim()}\": place can be working, later or finished, not \"{placeText}\".");
            entries.Add(new GoalProgress(list, title, place ?? GoalPlace.Working, Date(item, title, problems))
            {
                OddPlace = place is null ? placeText ?? "" : null,
                Spent = Items(item, "spent", $"\"{title}\", spent", problems).Select(s => (Name: s.Node.Kind == YamlNodeKind.Scalar ? s.Node.Value : Text(s.Node, "name"), s.Node))
                    .Where(s => !string.IsNullOrWhiteSpace(s.Name)).Select(s => new SpentNeed(s.Name!.Trim(), Amount(s.Node, s.Name, problems) ?? 1)).ToList(),
            });
        }
        foreach (var (key, _) in root?.Entries ?? [])
            if (key.Value is { } k && k is not ("name" or "have" or "entries")) problems.Add($"Sidecar doesn't read \"{k}\" in progress.");
        var name2 = Text(root, "name");
        return new Progress(string.IsNullOrWhiteSpace(name2) ? fallback : name2.Trim(), have, entries, problems, readable) { Held = held, Dates = dates };
    }


    // ---- reading nodes ----

    internal static YamlNodeInfo? Read(string path, List<string> problems, out bool readable)
    {
        readable = true;
        try
        {
            var root = YamlTree.Parse(TextFile.Read(path).Text).Root;
            if (root is null or { Kind: YamlNodeKind.Mapping } or { IsPlainEmpty: true }) return root;
            problems.Add($"{Path.GetFileName(path)} doesn't hold what Sidecar expects.");
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException or YamlDotNet.Core.YamlException or YamlPatchException)
        {
            problems.Add($"Couldn't read {Path.GetFileName(path)}: {e.Message}");
        }
        readable = false;
        return null;
    }

    private static YamlNodeInfo? Child(YamlNodeInfo? node, string key) =>
        node is { Kind: YamlNodeKind.Mapping } && node.FindKey(key) is var i and >= 0 ? node.Entries[i].Value : null;

    internal static string? Text(YamlNodeInfo? node, string key) => Child(node, key) is { Kind: YamlNodeKind.Scalar } value ? value.Value : null;

    internal static string? Filled(YamlNodeInfo node, string key) => Text(node, key)?.Trim() is { Length: > 0 } text ? text : null;

    /// <summary>A list of plain values, each once.</summary>
    internal static IReadOnlyList<string> Strings(YamlNodeInfo node, string key, string what, List<string> problems) =>
        Items(node, key, what, problems).Select(i => i.Node.Kind == YamlNodeKind.Scalar ? i.Node.Value?.Trim() ?? "" : "").Where(t => t.Length > 0).DistinctBy(Names.Key).ToList();

    internal static bool Flag(YamlNodeInfo node, string key) => Text(node, key)?.Trim().ToLowerInvariant() is "true" or "yes" or "on";

    internal static IEnumerable<(YamlNodeInfo Node, string Label)> Items(YamlNodeInfo? node, string key, string what, List<string> problems)
    {
        var value = Child(node, key);
        if (value is null or { IsPlainEmpty: true }) return [];
        if (value.Kind != YamlNodeKind.Sequence) { problems.Add($"\"{key}\" should be a list."); return []; }
        return value.Items.Select((item, i) => (item, $"{what} {i + 1}"));
    }

    /// <summary>A date that can't be read is reported, and the item still counts.</summary>
    private static DateOnly? Date(YamlNodeInfo node, string name, List<string> problems)
    {
        if (Text(node, "date") is not { } text || string.IsNullOrWhiteSpace(text)) return null;
        if (Day.Parse(text) is { } day) return day;
        problems.Add($"\"{name}\": a date looks like 2026-12-31.");
        return null;
    }

    private static int? Amount(YamlNodeInfo node, string name, List<string> problems) => Amount(node, name, problems, out _);

    private static int? Amount(YamlNodeInfo node, string name, List<string> problems, out bool broken)
    {
        broken = false;
        if (Child(node, "amount") is not { IsPlainEmpty: false } value) return null;
        if (int.TryParse(value.Value, NumberStyles.None, CultureInfo.InvariantCulture, out var amount)) return amount;
        broken = true;
        problems.Add($"\"{name}\": the amount has to be a whole number.");
        return null;
    }

    private static List<ListLink> Links(YamlNodeInfo node, string owner, List<string> problems)
    {
        var links = new List<ListLink>();
        foreach (var (item, _) in Items(node, "links", "Link", problems))
        {
            var url = item.Kind == YamlNodeKind.Scalar ? item.Value : Text(item, "url");
            if (GameLibrary.IsWebUrl(url)) links.Add(new ListLink(Text(item, "title"), url!.Trim()));
            else problems.Add($"{owner}: a link has to start with http:// or https://.");
        }
        return links;
    }
}
