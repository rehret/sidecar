using Sidecar.Core.Notes;
using Sidecar.Core.Yaml;

namespace Sidecar.Core.Config;

/// <summary>
/// Every change the settings screens make to games. Edits go through the YAML patcher, so the
/// user's comments and layout survive. Item edits name the item they expect at an index and
/// refuse when the file no longer has it there (changed in another editor since it was read).
/// </summary>
public sealed class GameEditor(string configFolder, IRecycleBin? recycleBin = null)
{
    private readonly IRecycleBin recycleBin = recycleBin ?? new WindowsRecycleBin();

    public string GamesFolder => GameLibrary.GamesFolder(configFolder);

    /// <summary>Creates games/&lt;slug&gt;/game.yaml and returns the folder name.</summary>
    public string CreateGame(string name)
    {
        RequireName(name);
        Directory.CreateDirectory(GamesFolder);
        var folder = Slug.Unique(name, f => Directory.Exists(Path.Combine(GamesFolder, f)));
        var path = Path.Combine(GamesFolder, folder);
        Directory.CreateDirectory(path);
        YamlFile.Edit(Path.Combine(path, GameLibrary.GameFileName), p => p.Set(["name"], name.Trim()));
        return folder;
    }

    /// <summary>
    /// Sets the name and renames the folder to match. Returns the folder name the game ends up in;
    /// when the folder can't be moved (a file in it is open elsewhere), the name still changes and
    /// problem says why the folder didn't.
    /// </summary>
    public string RenameGame(string folder, string newName, out string? problem)
    {
        RequireName(newName);
        problem = null;
        RequireFolder(folder);
        var path = Path.Combine(GamesFolder, folder);
        YamlFile.Edit(Path.Combine(path, GameLibrary.GameFileName), p => p.Set(["name"], newName.Trim()));
        var target = Slug.Unique(newName, f => Directory.Exists(Path.Combine(GamesFolder, f)), ignore: folder);
        if (target == folder) return folder;
        try
        {
            if (string.Equals(target, folder, StringComparison.OrdinalIgnoreCase))
            {
                // Windows won't move a folder onto itself in another case; go through a temporary name.
                var temp = Path.Combine(GamesFolder, $".{folder}.{Guid.NewGuid():N}");
                Directory.Move(path, temp);
                Directory.Move(temp, Path.Combine(GamesFolder, target));
            }
            else Directory.Move(path, Path.Combine(GamesFolder, target));
            return target;
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException)
        {
            problem = $"The name changed, but the folder \"{folder}\" couldn't be renamed: {e.Message}";
            return folder;
        }
    }

    /// <summary>Moves the game's whole folder, notes included, to the Recycle Bin.</summary>
    public void DeleteGame(string folder) => recycleBin.DeleteFolder(Path.Combine(GamesFolder, folder));

    /// <summary>Moves each picture to the Recycle Bin, and says which couldn't be moved once all were tried.</summary>
    public void RemovePictures(IEnumerable<UnusedPicture> pictures)
    {
        var problems = new List<string>();
        foreach (var picture in pictures)
        {
            try { recycleBin.Delete(picture.Path); }
            catch (Exception e) when (e is IOException or UnauthorizedAccessException) { problems.Add($"{Path.GetFileName(picture.Path)}: {e.Message}"); }
        }
        if (problems.Count > 0) throw new IOException($"Couldn't move {problems.Count} of the pictures to the Recycle Bin. {string.Join(" ", problems)}");
    }

    public void SetProcess(string folder, string? process) => Edit(folder, p =>
    {
        if (string.IsNullOrWhiteSpace(process)) p.Remove(["process"]);
        else p.Set(["process"], process.Trim());
    });

    // ---- pages ----

    public void AddPage(string folder, PageConfig page)
    {
        RequirePage(page);
        Edit(folder, p => p.Append(["pages"], [new("title", page.Title.Trim()), new("url", page.Url.Trim() is { Length: > 0 } url ? url : null), new("card", page.Card)]));
    }

    public void UpdatePage(string folder, int index, PageConfig expected, PageConfig page)
    {
        RequirePage(page);
        Edit(folder, p =>
        {
            Expect(p, c => c.Pages, index, expected, Same);
            if (page.Title.Trim() != expected.Title) p.Set(["pages", index, "title"], page.Title.Trim());
            if (page.Url.Trim() != expected.Url) p.Set(["pages", index, "url"], page.Url.Trim());
        });
    }

    public void RemovePage(string folder, int index, PageConfig expected) => Edit(folder, p =>
    {
        Expect(p, c => c.Pages, index, expected, Same);
        p.Remove(["pages", index]);
    });

    public void MovePage(string folder, int from, int to, PageConfig expected) => Edit(folder, p =>
    {
        Expect(p, c => c.Pages, from, expected, Same);
        p.Move(["pages"], from, to);
    });

    /// <summary>Sets the sites names are looked up at, the main one first. Each keeps its own lines and comments.</summary>
    /// <param name="shown">The ones this is a change to. Others in the file, such as one with a mistake in it, stay.</param>
    /// <param name="was">For each site, its place in <paramref name="shown"/>. Null for a new one.</param>
    public void SetLookups(string folder, IReadOnlyList<LookupConfig> sites, IReadOnlyList<LookupConfig> shown, IReadOnlyList<int?> was)
    {
        // One that had a mistake in it already doesn't stand in the way of changing another.
        if (sites.Where((s, i) => was[i] is not { } at || shown[at].Url.Trim() != s.Url.Trim()).Any(s => !LookupConfig.IsUsable(s.Url))) throw new ArgumentException(LookupConfig.Wanted);
        Edit(folder, p =>
        {
            string? Written(int at, string key) => p.Node(["lookup", at, key])?.Value?.Trim();
            var count = p.Node(["lookup"]) is { Kind: YamlNodeKind.Sequence } list ? list.Items.Count : 0;
            // Which of the new sites each line in the file is: -1 for one that goes, null for one that's left alone.
            var lines = Enumerable.Range(0, count).Select(at => shown.Any(s => s.Url.Trim() == Written(at, "url")) ? (int?)-1 : null).ToList();
            for (var i = 0; i < sites.Count; i++)
                if (was[i] is { } place && Enumerable.Range(0, count).Where(at => lines[at] == -1 && Written(at, "url") == shown[place].Url.Trim()).Append(-1).First() is var line and >= 0) lines[line] = i;
            for (var at = count - 1; at >= 0; at--)
                if (lines[at] == -1) { p.Take(["lookup", at]); lines.RemoveAt(at); }
            for (var at = 0; at < lines.Count; at++)
            {
                if (lines[at] is not { } i) continue;
                if (Written(at, "name") != sites[i].Name) p.Set(["lookup", at, "name"], sites[i].Name);
                if (Written(at, "url") != sites[i].Url.Trim()) p.Set(["lookup", at, "url"], sites[i].Url.Trim());
            }
            for (var i = 0; i < sites.Count; i++)
            {
                if (lines.Contains(i)) continue;
                p.Append(["lookup"], [new("name", sites[i].Name), new("url", sites[i].Url.Trim())]);
                lines.Add(i);
            }
            for (var i = 0; i < sites.Count; i++)
            {
                var (from, to) = (lines.IndexOf(i), lines.FindIndex(l => l >= i));   // those before it are in place
                if (from == to) continue;
                p.Move(["lookup"], from, to);
                lines.RemoveAt(from);
                lines.Insert(to, i);
            }
        });
    }

    // ---- apps ----

    public void AddApp(string folder, AppConfig app)
    {
        RequireApp(app);
        Edit(folder, p => p.Append(["apps"],
        [
            new("name", app.Name.Trim()),
            new("path", app.Path.Trim()),
            new("args", app.Args.Count > 0 ? app.Args : null),
            new("autostart", app.Autostart),
        ]));
    }

    public void UpdateApp(string folder, int index, AppConfig expected, AppConfig app)
    {
        RequireApp(app);
        Edit(folder, p =>
        {
            Expect(p, c => c.Apps, index, expected, Same);
            if (app.Name.Trim() != expected.Name) p.Set(["apps", index, "name"], app.Name.Trim());
            if (app.Path.Trim() != expected.Path) p.Set(["apps", index, "path"], app.Path.Trim());
            if (!app.Args.SequenceEqual(expected.Args))
            {
                if (app.Args.Count == 0) p.Remove(["apps", index, "args"]);
                else p.Set(["apps", index, "args"], app.Args);
            }
            if (app.Autostart != expected.Autostart) p.Set(["apps", index, "autostart"], app.Autostart);
        });
    }

    public void RemoveApp(string folder, int index, AppConfig expected) => Edit(folder, p =>
    {
        Expect(p, c => c.Apps, index, expected, Same);
        p.Remove(["apps", index]);
    });

    public void MoveApp(string folder, int from, int to, AppConfig expected) => Edit(folder, p =>
    {
        Expect(p, c => c.Apps, from, expected, Same);
        p.Move(["apps"], from, to);
    });

    // ---- helpers ----

    private void Edit(string folder, Action<YamlPatcher> edit)
    {
        RequireFolder(folder);
        YamlFile.Edit(Path.Combine(GamesFolder, folder, GameLibrary.GameFileName), edit);
    }

    /// <summary>Writing into a folder that was renamed or deleted elsewhere would bring back a near-empty game.</summary>
    private void RequireFolder(string folder)
    {
        if (!Directory.Exists(Path.Combine(GamesFolder, folder)))
            throw new DirectoryNotFoundException($"The game's folder \"{folder}\" no longer exists; nothing was changed.");
    }

    private static void Expect<T>(YamlPatcher p, Func<GameConfig, List<T>> list, int index, T expected, Func<T, T, bool> same)
    {
        var items = list(GameLibrary.Parse(p.Text) ?? new GameConfig());
        if (index < 0 || index >= items.Count || !same(items[index], expected))
            throw new GameChangedException();
    }

    private static bool Same(PageConfig a, PageConfig b) => a.Title == b.Title && a.Url == b.Url && a.Card == b.Card;
    private static bool Same(AppConfig a, AppConfig b) =>
        a.Name == b.Name && a.Path == b.Path && a.Autostart == b.Autostart && a.Args.SequenceEqual(b.Args);

    private static void RequireName(string name)
    {
        if (string.IsNullOrWhiteSpace(name)) throw new ArgumentException("A game needs a name.");
    }

    private static void RequirePage(PageConfig page)
    {
        if (!GameLibrary.IsWebUrl(page.Url?.Trim()) && !(page.Card is not null && string.IsNullOrWhiteSpace(page.Url))) throw new ArgumentException("A page's address must start with http:// or https://.");
    }

    private static void RequireApp(AppConfig app)
    {
        if (string.IsNullOrWhiteSpace(app.Path)) throw new ArgumentException("An app needs a program path.");
    }
}

/// <summary>The file changed in another editor since the settings screen read it.</summary>
public sealed class GameChangedException() : Exception("This game's file changed outside Sidecar. The settings have been reloaded; try again.");
