using Sidecar.Core.Lists.Needs;
using Sidecar.Core.Yaml;

namespace Sidecar.Core.Lists.Tracking;

/// <summary>
/// A playthrough's progress file while it's being changed: what's held, and a record of where each goal stands and
/// what was used up on it.
/// </summary>
internal sealed class ProgressFile
{
    private readonly YamlPatcher patcher;

    private ProgressFile(YamlPatcher patcher) => this.patcher = patcher;

    /// <summary>Opens a progress file, or starts one, makes the change, and writes it.</summary>
    public static void Edit(string path, Action<ProgressFile> change) =>
        YamlFile.Edit(path, patcher => change(new ProgressFile(patcher)));

    public void SetName(string name) => patcher.Set(["name"], name);

    // ---- what's held ----

    /// <summary>Sets how many of something are held, and since when. Zero takes it out.</summary>
    public void SetHeld(ItemKey item, int amount, DateOnly? date)
    {
        var line = RemoveRepeatedHeld(item, amount);
        if (amount <= 0) return;
        if (line < 0)
        {
            var written = amount == 1 ? (int?)null : amount;
            patcher.Append(["have"],
            [
                new("name", item.Name.Trim()), new("list", item.List), new("goal", item.Goal?.Trim()),
                new("amount", written), new("date", FormatDate(date))
            ]);
            return;
        }

        object[] amountPath = ["have", FindHeld(item), "amount"];
        if (amount > 1) patcher.Set(amountPath, amount);
        else patcher.Remove(amountPath);
        SetDate(["have", FindHeld(item), "date"], date);
    }

    /// <summary>
    /// Keeps one line per thing: a repeat, a plain name, or something no longer held comes out. Returns the line
    /// that's kept, or -1.
    /// </summary>
    private int RemoveRepeatedHeld(ItemKey item, int amount)
    {
        var kept = -1;
        for (var line = CountItems("have") - 1; line >= 0; line--)
        {
            if (patcher.Node(["have", line]) is not { } node || ReadHeld(node) != item) continue;
            var remove = kept >= 0 || amount <= 0 || node.Kind == YamlNodeKind.Scalar;
            if (remove) patcher.Remove(["have", line]);
            else kept = line;
        }

        return kept;
    }

    private int FindHeld(ItemKey item) =>
        patcher.Node(["have"])!.Items.ToList().FindIndex(node => ReadHeld(node) == item);

    /// <summary>What a line says is held. Null for one that's written wrong.</summary>
    private static ItemKey? ReadHeld(YamlNodeInfo node)
    {
        var name = node.Kind == YamlNodeKind.Scalar ? node.Value : ListFiles.Text(node, "name");
        var list = ListFiles.Filled(node, "list");
        var goal = ListFiles.Filled(node, "goal");
        if (string.IsNullOrWhiteSpace(name)) return null;
        if (list is null != goal is null) return null;
        return new ItemKey(name.Trim(), list, goal);
    }

    // ---- goal records ----

    /// <summary>Writes where a goal stands. An existing record changes in place, so a comment on it stays.</summary>
    public void PutRecord(GoalProgress record)
    {
        var line = RemoveRepeatedRecords(record.List, record.Title);
        if (line < 0)
        {
            patcher.Append(["entries"],
            [
                new("list", record.List), new("title", record.Title.Trim()), new("place", FormatPlace(record)),
                new("date", FormatDate(record.Date))
            ]);
            line = CountItems("entries") - 1;
        }
        else
        {
            object[] placePath = ["entries", line, "place"];
            if (FormatPlace(record) is { } place) patcher.Set(placePath, place);
            else patcher.Remove(placePath);
            SetDate(["entries", line, "date"], record.Date);
        }

        object[] spentPath = ["entries", line, "spent"];
        if (patcher.Node(spentPath) is not null) patcher.Remove(spentPath);
        foreach (var spent in record.Spent)
            patcher.Append(spentPath, [new("name", spent.Name), new("amount", spent.Amount)]);
    }

    /// <summary>Of two records for one goal, the later one counts; the earlier ones come out. Returns the one kept, or -1.</summary>
    private int RemoveRepeatedRecords(string list, string title)
    {
        var kept = -1;
        for (var line = CountItems("entries") - 1; line >= 0; line--)
        {
            if (!IsRecordFor(line, list, title)) continue;
            if (kept < 0)
            {
                kept = line;
                continue;
            }

            patcher.Remove(["entries", line]);
            kept--;
        }

        return kept;
    }

    public void RemoveRecords(string list, string title)
    {
        for (var line = CountItems("entries") - 1; line >= 0; line--)
        {
            if (IsRecordFor(line, list, title)) patcher.Remove(["entries", line]);
        }
    }

    private bool IsRecordFor(int line, string list, string title)
    {
        var writtenList = ReadValue(["entries", line, "list"]);
        if (!string.Equals(writtenList, list, StringComparison.OrdinalIgnoreCase)) return false;
        return ReadValue(["entries", line, "title"]) is { } writtenTitle && Names.Same(writtenTitle, title);
    }

    /// <summary>A place that was written wrong is kept as it was; one that was empty stays empty.</summary>
    private static string? FormatPlace(GoalProgress record)
    {
        if (record.OddPlace is not { } odd) return record.Place.ToString().ToLowerInvariant();
        return odd.Length == 0 ? null : odd;
    }

    // ---- reading and writing ----

    private void SetDate(object[] path, DateOnly? date)
    {
        if (date is { } day) patcher.Set(path, Day.Text(day));
        else if (patcher.Node(path) is not null) patcher.Remove(path);
    }

    private static string? FormatDate(DateOnly? date) => date is { } day ? Day.Text(day) : null;

    private int CountItems(string key) =>
        patcher.Node([key]) is { Kind: YamlNodeKind.Sequence } list ? list.Items.Count : 0;

    private string? ReadValue(IReadOnlyList<object> path) =>
        patcher.Node(path) is { Kind: YamlNodeKind.Scalar } scalar ? scalar.Value : null;
}