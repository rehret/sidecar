using Sidecar.Core.Config;
using Sidecar.Core.Lists.Goals;
using Sidecar.Core.Lists.Needs;
using Sidecar.Core.Yaml;

namespace Sidecar.Core.Lists;

/// <summary>
/// A list file while it's being changed. Goals, needs and links are found by name in the file as it is now, so an
/// edit made elsewhere is never written over at a stale position. Throws <see cref="GameChangedException"/> when
/// something it's told to change is gone.
/// </summary>
internal sealed class GoalListFile
{
    private static readonly object[] GoalsPath = ["entries"];

    private readonly YamlPatcher patcher;

    private GoalListFile(YamlPatcher patcher) => this.patcher = patcher;

    /// <summary>Opens a list file, makes the change, and writes it. Throws when the file is gone.</summary>
    public static void Edit(GoalListDefinition list, Action<GoalListFile> change)
    {
        if (!File.Exists(list.Path)) throw new GameChangedException();
        YamlFile.Edit(list.Path, patcher => change(new GoalListFile(patcher)));
    }

    /// <summary>A list's text being changed in memory, such as one from a shared game.</summary>
    public static GoalListFile Over(YamlPatcher patcher) => new(patcher);

    /// <summary>Writes a new list file with only a name.</summary>
    public static void Create(string path, string name) => YamlFile.Edit(path, patcher => patcher.Set(["name"], name));

    public void SetName(string name) => patcher.Set(["name"], name);

    // ---- goals ----

    /// <summary>The title itself when no goal has it, else the first of "title 2", "title 3"... that's free.</summary>
    public string FindFreeTitle(string title)
    {
        var free = title;
        for (var number = 2; FindIndex(GoalsPath, "title", free) >= 0; number++) free = $"{title} {number}";
        return free;
    }

    public bool HasGoal(string title) => FindIndex(GoalsPath, "title", title) >= 0;

    public void AddGoal(string title, string? card, string? lookup, ListLink? link)
    {
        patcher.Append(GoalsPath, [new("title", title), new("card", card), new("lookup", lookup)]);
        if (link is not null) patcher.Append(["entries", CountItems(GoalsPath) - 1, "links"], CreateLinkItem(link));
    }

    /// <summary>Renames a goal, and the goal in what includes it.</summary>
    public void RenameGoal(string title, string newTitle)
    {
        patcher.Set(["entries", FindGoal(title), "title"], newTitle);
        ReplaceInIncludes(title, newTitle);
    }

    /// <summary>Takes a goal out, and out of what includes it.</summary>
    public void RemoveGoal(string title)
    {
        patcher.Remove(["entries", FindGoal(title)]);
        ReplaceInIncludes(title, null);
    }

    /// <summary>Cuts a goal out as it's written, to be put into another list.</summary>
    public (IReadOnlyList<string> Lines, int Indent) TakeGoal(string title) =>
        patcher.Take(["entries", FindGoal(title)]);

    /// <summary>Puts a goal cut from another list at the end.</summary>
    public void PutGoal((IReadOnlyList<string> Lines, int Indent) taken) => patcher.Put(GoalsPath, taken);

    public void MoveGoal(string title, int by)
    {
        var from = FindGoal(title);
        var to = Math.Clamp(from + by, 0, CountItems(GoalsPath) - 1);
        if (to != from) patcher.Move(GoalsPath, from, to);
    }

    /// <summary>Sets a value of a goal, or with null takes it out.</summary>
    public void SetGoalValue(string title, string key, string? value)
    {
        object[] path = ["entries", FindGoal(title), key];
        if (value is null) patcher.Remove(path);
        else patcher.Set(path, value);
    }

    public void SetNotes(string title, string notes)
    {
        object[] path = ["entries", FindGoal(title), "notes"];
        if (string.IsNullOrWhiteSpace(notes)) patcher.Remove(path);
        else patcher.Set(path, notes.Trim().Replace("\r\n", "\n"));
    }

    /// <summary>Makes one goal part of another, written with the smaller one's title as the file has it.</summary>
    public void Include(string title, string smaller)
    {
        var bigger = FindGoal(title);
        var smallerTitle = ReadValue(["entries", FindGoal(smaller), "title"])!;
        var includes = ReadIncludes(bigger);
        if (!includes.Any(included => Names.Same(included, smaller)))
            WriteIncludes(bigger, [.. includes, smallerTitle]);
    }

    public void Exclude(string title, string smaller)
    {
        var bigger = FindGoal(title);
        WriteIncludes(bigger, ReadIncludes(bigger).Where(included => !Names.Same(included, smaller)).ToList());
    }

    /// <summary>Renames a goal in what includes it, or with null takes it out.</summary>
    private void ReplaceInIncludes(string title, string? newTitle)
    {
        for (var goal = 0; goal < CountItems(GoalsPath); goal++)
        {
            var includes = ReadIncludes(goal);
            if (!includes.Any(included => Names.Same(included, title))) continue;
            var replaced = includes.Select(included => Names.Same(included, title) ? newTitle : included)
                .OfType<string>();
            WriteIncludes(goal, replaced.DistinctBy(Names.Key).ToList());
        }
    }

    private List<string> ReadIncludes(int goal)
    {
        if (patcher.Node(["entries", goal, "includes"]) is not { Kind: YamlNodeKind.Sequence } includes) return [];
        return includes.Items.Select(item => item.Value?.Trim() ?? "").Where(title => title.Length > 0).ToList();
    }

    private void WriteIncludes(int goal, IReadOnlyList<string> titles)
    {
        object[] path = ["entries", goal, "includes"];
        if (titles.Count == 0) patcher.Remove(path);
        else patcher.Set(path, titles);
    }

    /// <summary>
    /// Turns goals into needs of one goal: a new goal where the first of them was, or one that's there. Links come
    /// along, and notes go to the goal's.
    /// </summary>
    /// <param name="consumed">For each moving goal, whether its name is used up elsewhere in the game.</param>
    public void Group(string goal,
        IReadOnlyList<GoalDefinition> moving,
        IReadOnlyDictionary<GoalDefinition, bool?> consumed)
    {
        if (!HasGoal(goal)) AddGoalBefore(goal, moving.Min(definition => FindGoal(definition.Title)));
        foreach (var definition in moving)
        {
            var target = FindGoal(goal);
            var usedUp = consumed[definition] == true ? true : (bool?)null;
            if (FindNeed(target, definition.Title) < 0)
                patcher.Append(["entries", target, "needs"], [new("name", definition.Title), new("usedUp", usedUp)]);
            CopyLinksToNeed(goal, definition);
        }

        AppendNotes(goal, moving);
        foreach (var definition in moving) RemoveGoal(definition.Title);
    }

    private void AddGoalBefore(string title, int position)
    {
        patcher.Append(GoalsPath, [new("title", title)]);
        var last = CountItems(GoalsPath) - 1;
        if (last != position) patcher.Move(GoalsPath, last, position);
    }

    private void CopyLinksToNeed(string goal, GoalDefinition definition)
    {
        if (definition.Links.Count == 0) return;
        List<object> links = [.. FindNeedPath(goal, definition.Title), "links"];
        foreach (var link in definition.Links)
        {
            if (FindLink(links, link) < 0) patcher.Append(links, CreateLinkItem(link));
        }
    }

    private void AppendNotes(string goal, IReadOnlyList<GoalDefinition> moving)
    {
        var notes = moving.Where(definition => !string.IsNullOrWhiteSpace(definition.Notes))
            .Select(definition => $"{definition.Title}: {definition.Notes.Trim()}").ToList();
        if (notes.Count == 0) return;
        object[] path = ["entries", FindGoal(goal), "notes"];
        var existing = ReadValue(path)?.Trim() ?? "";
        var lines = notes.Prepend(existing).Where(line => line.Length > 0);
        patcher.Set(path, string.Join("\n", lines).Replace("\r\n", "\n"));
    }

    // ---- needs ----

    public bool HasNeed(string title, string need) => FindNeed(FindGoal(title), need) >= 0;

    public void AddNeed(string title, Requirement need) =>
        patcher.Append(["entries", FindGoal(title), "needs"], CreateNeedItem(need));

    public void RemoveNeed(string title, string need) => patcher.Remove(FindNeedPath(title, need));

    /// <summary>Sets a need's amount, or with null takes it out, which means one.</summary>
    public void SetAmount(string title, string need, int? amount)
    {
        object[] path = [.. FindNeedPath(title, need), "amount"];
        if (amount is null) patcher.Remove(path);
        else patcher.Set(path, amount.Value);
    }

    /// <summary>Sets a flag of a need, such as nice, part or usedUp. Off is written by leaving it out.</summary>
    public void SetNeedFlag(string title, string need, string flag, bool on) =>
        SetFlag(FindNeedPath(title, need), flag, on);

    public void RenameNeed(string title, string need, string newName) =>
        patcher.Set([.. FindNeedPath(title, need), "name"], newName);

    public void MoveNeed(string title, string need, int by)
    {
        var goal = FindGoal(title);
        var from = FindNeed(goal, need);
        if (from < 0) throw new GameChangedException();
        object[] needs = ["entries", goal, "needs"];
        var to = Math.Clamp(from + by, 0, CountItems(needs) - 1);
        if (to != from) patcher.Move(needs, from, to);
    }

    /// <summary>Moves a need, with its links, to another goal in this list.</summary>
    public void MoveNeedTo(string title, string need, string target)
    {
        var from = FindGoal(title);
        var index = FindNeed(from, need);
        if (index < 0) throw new GameChangedException();
        patcher.MoveTo(["entries", from, "needs", index], ["entries", FindGoal(target), "needs"]);
    }

    /// <summary>Sets a flag on every need with this name that isn't a part. Returns how many goals changed.</summary>
    public int SetSharedNeedFlag(string name, string flag, bool on) =>
        ChangeSharedNeeds(name, path => SetFlag(path, flag, on));

    /// <summary>Renames every need with this name that isn't a part. Returns how many goals changed.</summary>
    public int RenameSharedNeed(string name, string newName) =>
        ChangeSharedNeeds(name, path => patcher.Set([.. path, "name"], newName));

    private int ChangeSharedNeeds(string name, Action<object[]> change)
    {
        var changedGoals = 0;
        for (var goal = 0; goal < CountItems(GoalsPath); goal++)
        {
            var changed = false;
            for (var need = 0; need < CountItems(["entries", goal, "needs"]); need++)
            {
                if (!Names.Same(ReadNeedName(goal, need), name)) continue;
                if (IsPart(goal, need)) continue;
                change(MakeNeedMapping(goal, need));
                changed = true;
            }

            if (changed) changedGoals++;
        }

        return changedGoals;
    }

    private bool IsPart(int goal, int need) =>
        patcher.Node(["entries", goal, "needs", need]) is { } node && ListFiles.Flag(node, "part");

    private static KeyValuePair<string, object?>[] CreateNeedItem(Requirement need) =>
    [
        new("name", need.Name.Trim()),
        new("amount", need.Amount),
        new("part", need.GoalSpecific ? true : null),
        new("nice", need.Optional ? true : null),
        new("usedUp", need.Consumed ? true : null),
    ];

    // ---- links ----

    /// <summary>Adds a link to a goal, or to one of its needs, unless the same address is there already.</summary>
    public void AddLink(string title, string? need, ListLink link)
    {
        var links = FindLinksPath(title, need);
        if (FindLink(links, link) < 0) patcher.Append(links, CreateLinkItem(link));
    }

    public void RemoveLink(string title, string? need, ListLink link)
    {
        var links = FindLinksPath(title, need);
        var index = FindLink(links, link);
        if (index >= 0) patcher.Remove([.. links, index]);
    }

    /// <summary>Cuts a link out as it's written, to be put into another list.</summary>
    public (IReadOnlyList<string> Lines, int Indent) TakeLink(string title, string? need, ListLink link)
    {
        var links = FindLinksPath(title, need);
        var index = FindLink(links, link);
        if (index < 0) throw new GameChangedException();
        return patcher.Take([.. links, index]);
    }

    /// <summary>Puts a link cut from another list on a goal, unless the goal has that link already.</summary>
    public void PutLink(string title, ListLink link, (IReadOnlyList<string> Lines, int Indent) taken)
    {
        var links = FindLinksPath(title, null);
        if (FindLink(links, link) < 0) patcher.Put(links, taken);
    }

    /// <summary>Moves a link to another goal in this list. When that goal has the link already, this one just goes.</summary>
    public void MoveLinkTo(string title, string? need, ListLink link, string target)
    {
        var links = FindLinksPath(title, need);
        var targetLinks = FindLinksPath(target, null);
        var index = FindLink(links, link);
        if (index < 0) throw new GameChangedException();
        if (FindLink(targetLinks, link) >= 0) patcher.Remove([.. links, index]);
        else patcher.MoveTo([.. links, index], targetLinks);
    }

    /// <summary>Gives a link another title or address, where it is. Throws when the new address is there already.</summary>
    public void UpdateLink(string title, string? need, ListLink link, ListLink changed)
    {
        var links = FindLinksPath(title, need);
        var index = FindLink(links, link);
        if (index < 0) throw new GameChangedException();
        var addressChanges = changed.Url != link.Url;
        for (var other = 0; other < CountItems(links); other++)
        {
            if (other == index || !addressChanges) continue;
            if (ReadLink(links, other).Url == changed.Url)
                throw new ArgumentException($"\"{need ?? title}\" already has a link to that page.");
        }

        object[] path = [.. links, index];
        if (patcher.Node(path) is { Kind: YamlNodeKind.Scalar }) patcher.NameItem(path, "url");
        if (addressChanges) patcher.Set([.. path, "url"], changed.Url);
        var name = Names.Clean(changed.Title ?? "");
        // An emptied title stays as "", since its line usually holds the list dash too.
        if (name.Length > 0 || patcher.Node([.. path, "title"]) is not null) patcher.Set([.. path, "title"], name);
    }

    public void MoveLink(string title, string? need, ListLink link, int by)
    {
        var links = FindLinksPath(title, need);
        var from = FindLink(links, link);
        if (from < 0) throw new GameChangedException();
        var to = Math.Clamp(from + by, 0, CountItems(links) - 1);
        if (to != from) patcher.Move(links, from, to);
    }

    /// <summary>The path to the links of a goal, or of one of its needs.</summary>
    private List<object> FindLinksPath(string title, string? need)
    {
        object[] owner = need is null ? ["entries", FindGoal(title)] : FindNeedPath(title, need);
        return [.. owner, "links"];
    }

    private (string? Title, string? Url) ReadLink(IReadOnlyList<object> links, int index)
    {
        var title = ReadValue([.. links, index, "title"]);
        var url = ReadValue([.. links, index, "url"]) ?? ReadValue([.. links, index]);
        return (title, url?.Trim());
    }

    /// <summary>A link's position: the one with the same title and address if there is one, else the same address.</summary>
    private int FindLink(IReadOnlyList<object> links, ListLink link)
    {
        var all = Enumerable.Range(0, CountItems(links)).Select(index => ReadLink(links, index)).ToList();
        var exact = all.FindIndex(written => written.Url == link.Url && written.Title == link.Title);
        return exact >= 0 ? exact : all.FindIndex(written => written.Url == link.Url);
    }

    private static KeyValuePair<string, object?>[] CreateLinkItem(ListLink link)
    {
        var title = string.IsNullOrWhiteSpace(link.Title) ? null : Names.Clean(link.Title);
        return [new("title", title), new("url", link.Url)];
    }

    // ---- finding things by name ----

    /// <summary>A goal's position. Throws when it's gone.</summary>
    private int FindGoal(string title)
    {
        var index = FindIndex(GoalsPath, "title", title);
        return index >= 0 ? index : throw new GameChangedException();
    }

    private int FindNeed(int goal, string name)
    {
        for (var need = 0; need < CountItems(["entries", goal, "needs"]); need++)
        {
            if (Names.Same(ReadNeedName(goal, need), name)) return need;
        }

        return -1;
    }

    /// <summary>The path to a need, as a mapping that can hold more than its name. Throws when it's gone.</summary>
    private object[] FindNeedPath(string title, string need)
    {
        var goal = FindGoal(title);
        var index = FindNeed(goal, need);
        return index >= 0 ? MakeNeedMapping(goal, index) : throw new GameChangedException();
    }

    /// <summary>A need is a mapping, or just a name.</summary>
    private string ReadNeedName(int goal, int need)
    {
        if (patcher.Node(["entries", goal, "needs", need]) is { Kind: YamlNodeKind.Scalar } plain)
            return plain.Value ?? "";
        return ReadValue(["entries", goal, "needs", need, "name"]) ?? "";
    }

    /// <summary>The path to a need, first turning one that's just a name into a mapping.</summary>
    private object[] MakeNeedMapping(int goal, int need)
    {
        object[] path = ["entries", goal, "needs", need];
        if (patcher.Node(path) is { Kind: YamlNodeKind.Scalar }) patcher.NameItem(path, "name");
        return path;
    }

    private int FindIndex(IReadOnlyList<object> listPath, string key, string value)
    {
        for (var index = 0; index < CountItems(listPath); index++)
        {
            if (ReadValue([.. listPath, index, key]) is { } written && Names.Same(written, value)) return index;
        }

        return -1;
    }

    private void SetFlag(object[] path, string flag, bool on)
    {
        if (on) patcher.Set([.. path, flag], true);
        else patcher.Remove([.. path, flag]);
    }

    private int CountItems(IReadOnlyList<object> path) =>
        patcher.Node(path) is { Kind: YamlNodeKind.Sequence } list ? list.Items.Count : 0;

    private string? ReadValue(IReadOnlyList<object> path) =>
        patcher.Node(path) is { Kind: YamlNodeKind.Scalar } scalar ? scalar.Value : null;
}