using System.Text;
using System.Text.RegularExpressions;

namespace Sidecar.Core.Yaml;

/// <summary>
/// Edits YAML as text: each change is spliced in at the positions the parser reports,
/// so lines it doesn't touch, comments and key order stay exactly as written.
/// Paths are keys (string) and list indexes (int) from the root, e.g. ["apps", 0, "autostart"].
/// Edits it can't make safely throw <see cref="YamlPatchException"/> and leave the text unchanged.
/// </summary>
public sealed partial class YamlPatcher(string text)
{
    public string Text
    {
        get;
        private set
        {
            if (field == value) return;
            (field, tree) = (value, null);
        }
    } = text;

    /// <summary>The text as it is now, parsed. Looking things up is most of the work, so it's kept until the text changes.</summary>
    private YamlTree Tree => tree ??= YamlTree.Parse(Text);
    private YamlTree? tree;

    private string Newline => Text.Contains("\r\n") ? "\r\n" : "\n";

    /// <summary>Sets a scalar (string, bool, number) or a list of strings, adding the key to its mapping if missing.</summary>
    public void Set(IReadOnlyList<object> path, object value)
    {
        var (parent, last) = ResolveParent(path);
        if (last is not string key) throw new YamlPatchException("Only mapping keys can be set.");
        var rendered = YamlScalar.Render(value);

        if (parent is null)
        {
            AppendRootLine($"{key}: {rendered}");
            return;
        }
        RequireBlockMapping(parent, path);
        var i = parent.FindKey(key);
        if (i < 0)
        {
            InsertAfterContent(parent.End, $"{Indent(Column(parent.Start))}{key}: {rendered}");
            return;
        }

        var (k, v) = parent.Entries[i];
        if (v.Kind == YamlNodeKind.Scalar && !(v.IsPlainEmpty && v.Start == v.End))
        {
            Replace(v.Start, v.End, rendered);
            return;
        }
        if (v.Kind == YamlNodeKind.Mapping)
            throw new YamlPatchException($"'{key}' holds a mapping; Sidecar won't replace it with a value.");
        if (v is { Kind: YamlNodeKind.Sequence, IsFlow: false } && value is IEnumerable<string> strings
            && v.Items.All(i => i.Kind == YamlNodeKind.Scalar))
        {
            var list = strings.ToList();
            if (list.Count > 0) { SetBlockList(path, list); return; }
        }
        // An empty value, or a sequence being replaced by a flow list: rewrite everything after the colon.
        Replace(ColonAfter(k), v.End, " " + rendered);
    }

    /// <summary>Removes a key and its value, or an item from a list, with the lines it occupied.</summary>
    public void Remove(IReadOnlyList<object> path)
    {
        var (parent, last) = ResolveParent(path);
        if (parent is null) return;
        if (last is string key)
        {
            RequireBlockMapping(parent, path);
            var i = parent.FindKey(key);
            if (i < 0) return;
            var (k, v) = parent.Entries[i];
            var lineStart = LineStart(k.Start);
            if (!IsBlank(lineStart, k.Start))
                throw new YamlPatchException($"'{key}' shares its line with a list dash; Sidecar won't remove it.");
            RemoveRange(lineStart, LineEndWithBreak(v.End == v.Start ? k.End : v.End));
            return;
        }
        var index = (int)last;
        var (start, end) = ItemLines(parent, index, path);
        RemoveRange(start, end);
    }

    /// <summary>Appends a mapping item to a list, creating the list if its key is missing or empty.</summary>
    public void Append(IReadOnlyList<object> listPath, IReadOnlyList<KeyValuePair<string, object?>> item) =>
        AppendText(listPath, (dash, offset) => ItemText(item, dash, offset));

    /// <summary>Moves an item, as it's written and with any comment right above it, to the end of another list.</summary>
    internal void MoveTo(IReadOnlyList<object> itemPath, IReadOnlyList<object> listPath) => Put(listPath, Take(itemPath));

    /// <summary>Takes an item out, as it's written and with any comment right above it. Also says in which column its dash was.</summary>
    internal (IReadOnlyList<string> Lines, int Dash) Take(IReadOnlyList<object> itemPath)
    {
        var (list, last) = ResolveParent(itemPath);
        var (line, end) = ItemLines(list!, (int)last, itemPath);
        var start = WithComments(list!, (int)last);
        var was = Text[line..].TakeWhile(c => c is ' ' or '\t').Count();
        var lines = Text[start..end].TrimEnd('\r', '\n').Split('\n').Select(l => l.TrimEnd('\r')).ToList();
        RemoveRange(start, end);
        return (lines, was);
    }

    /// <summary>Adds an item that was taken out of a list, here or in another file, to the end of one.</summary>
    internal void Put(IReadOnlyList<object> listPath, (IReadOnlyList<string> Lines, int Dash) item)
    {
        var (lines, was) = item;
        // Every line by as much, which keeps what's inside where it was to the dash, also in a block of text.
        AppendText(listPath, (dash, _) => string.Join(Newline, lines.Select(l => l.Trim().Length == 0 ? l
            : dash >= was ? Indent(dash - was) + l : l[Math.Min(was - dash, l.TakeWhile(c => c == ' ').Count())..])));
    }

    /// <param name="text">Writes the item, from the column of its dash and how far after that its contents start.</param>
    private void AppendText(IReadOnlyList<object> listPath, Func<int, int, string> text)
    {
        var (parent, last) = ResolveParent(listPath);
        if (last is not string key) throw new YamlPatchException("Lists are found by their key.");

        if (parent is null)
        {
            AppendRootLine($"{key}:{Newline}{text(2, 2)}");
            return;
        }
        RequireBlockMapping(parent, listPath);
        var keyColumn = Column(parent.Start);
        var i = parent.FindKey(key);
        if (i < 0)
        {
            InsertAfterContent(parent.End, $"{Indent(keyColumn)}{key}:{Newline}{text(keyColumn + 2, 2)}");
            return;
        }

        var (k, v) = parent.Entries[i];
        switch (v)
        {
            case { Kind: YamlNodeKind.Scalar, IsPlainEmpty: true }:
            case { Kind: YamlNodeKind.Sequence, IsFlow: true, Items.Count: 0 }:
            {
                // Drop any "[]", then start the list on the next line, so a comment after the key stays on its line.
                var colon = ColonAfter(k);
                if (v.Kind == YamlNodeKind.Sequence) Replace(colon, v.End, "");
                Insert(LineContentEnd(colon), Newline + text(keyColumn + 2, 2));
                return;
            }
            case { Kind: YamlNodeKind.Sequence, IsFlow: false }:
            {
                var dash = Column(v.Start);
                var first = v.Items[0];
                var offset = first.Kind == YamlNodeKind.Mapping && !first.IsFlow ? Column(first.Start) - dash : 2;
                InsertAfterContent(v.End, text(dash, offset));
                return;
            }
            default:
                throw new YamlPatchException($"'{key}' isn't a list Sidecar can add to (only block lists, empty values and []).");
        }
    }

    /// <summary>Turns a list item that's just a value into a mapping holding it under a key: "- X" becomes "- name: X".</summary>
    internal void NameItem(IReadOnlyList<object> path, string key)
    {
        if (Resolve(path) is not { Kind: YamlNodeKind.Scalar } item) throw new YamlPatchException("Only a plain list item can be named.");
        if (Resolve(path.Take(path.Count - 1).ToList()) is { IsFlow: true }) throw new YamlPatchException("Sidecar can't edit items in inline [...] lists.");
        Insert(item.Start, key + ": ");
    }

    /// <summary>Moves a list item, with its lines and any comment right above it, to a new position in the same list.</summary>
    public void Move(IReadOnlyList<object> listPath, int from, int to)
    {
        if (from == to) return;
        var list = Resolve(listPath) ?? throw new YamlPatchException("List not found.");
        if (list.Kind != YamlNodeKind.Sequence || list.IsFlow) throw new YamlPatchException("Only block lists can be reordered.");
        if (to < 0 || to >= list.Items.Count) throw new ArgumentOutOfRangeException(nameof(to));

        var itemPath = listPath.Append(from).ToList();
        var (parent, _) = ResolveParent(itemPath);
        var (_, end) = ItemLines(parent!, from, itemPath);
        var start = WithComments(list, from);
        var block = Text[start..end];
        if (!block.EndsWith('\n')) block += Newline;
        RemoveRange(start, end);

        list = Resolve(listPath)!;
        if (to < list.Items.Count)
            Insert(WithComments(list, to), block);
        else
            InsertAfterContent(list.End, block.TrimEnd('\r', '\n'));
    }

    /// <summary>Edits a block list of scalars item by item, so comments on the items that stay are kept.</summary>
    private void SetBlockList(IReadOnlyList<object> path, List<string> values)
    {
        for (var i = 0; ; i++)
        {
            var list = Resolve(path)!;
            if (i < values.Count && i < list.Items.Count)
            {
                var item = list.Items[i];
                if (item.Value != values[i]) Replace(item.Start, item.End, YamlScalar.RenderString(values[i]));
            }
            else if (i < values.Count)
            {
                var first = list.Items[0];
                var prefix = Text[LineStart(first.Start)..first.Start];
                if (!DashPrefix().IsMatch(prefix)) throw new YamlPatchException("A list item doesn't start its own line; Sidecar won't add to it.");
                InsertAfterContent(list.End, prefix + YamlScalar.RenderString(values[i]));
            }
            else if (i < list.Items.Count)
            {
                // Remove the surplus from the end, so earlier positions stay valid.
                for (var j = list.Items.Count - 1; j >= values.Count; j--)
                {
                    var current = Resolve(path)!;
                    var (start, end) = ItemLines(current, j, path);
                    RemoveRange(start, end);
                }
                return;
            }
            else return;
        }
    }

    // ---- resolution ----

    /// <summary>The node at a path in the text as it is now, or null.</summary>
    internal YamlNodeInfo? Node(IReadOnlyList<object> path) => Resolve(path);

    private YamlNodeInfo? Resolve(IReadOnlyList<object> path)
    {
        var node = Tree.Root;
        foreach (var segment in path)
        {
            if (node is null) return null;
            node = segment switch
            {
                string key when node.Kind == YamlNodeKind.Mapping => node.FindKey(key) is var i and >= 0 ? node.Entries[i].Value : null,
                int index when node.Kind == YamlNodeKind.Sequence => index >= 0 && index < node.Items.Count ? node.Items[index] : null,
                _ => null,
            };
        }
        return node;
    }

    /// <summary>The node holding the last segment, or null when the document is empty and the path is a root key.</summary>
    private (YamlNodeInfo? Parent, object Last) ResolveParent(IReadOnlyList<object> path)
    {
        if (path.Count == 0) throw new ArgumentException("Empty path.");
        var parentPath = path.Take(path.Count - 1).ToList();
        var parent = Resolve(parentPath);
        if (parent is null && (parentPath.Count > 0 || Tree.Root is not null))
            throw new YamlPatchException($"Nothing at {string.Join(".", parentPath)}.");
        if (parent is { Kind: YamlNodeKind.Scalar, IsPlainEmpty: true } && parentPath.Count == 0) return (null, path[^1]);
        return (parent, path[^1]);
    }

    private static void RequireBlockMapping(YamlNodeInfo node, IReadOnlyList<object> path)
    {
        if (node.Kind != YamlNodeKind.Mapping) throw new YamlPatchException($"Expected a mapping holding {path[^1]}.");
        if (node.IsFlow) throw new YamlPatchException("Sidecar can't edit inline {...} mappings.");
    }

    /// <summary>Where an item starts, counting comment lines directly above it. A "#" inside the item before isn't a comment.</summary>
    private int WithComments(YamlNodeInfo list, int index)
    {
        var start = LineStart(list.Items[index].Start);
        var floor = index == 0 ? 0 : list.Items[index - 1].End;
        while (start > 0 && LineStart(start - 1) is var above && above >= floor && Text[above..start].TrimStart(' ', '\t').StartsWith('#')) start = above;
        return start;
    }

    private (int Start, int End) ItemLines(YamlNodeInfo list, int index, IReadOnlyList<object> path)
    {
        if (list.Kind != YamlNodeKind.Sequence) throw new YamlPatchException($"Expected a list at {path.Count - 1}.");
        if (list.IsFlow) throw new YamlPatchException("Sidecar can't remove items from inline [...] lists.");
        if (index < 0 || index >= list.Items.Count) throw new ArgumentOutOfRangeException(nameof(index));
        var item = list.Items[index];
        var lineStart = LineStart(item.Start);
        if (!DashPrefix().IsMatch(Text[lineStart..item.Start]))
            throw new YamlPatchException("A list item doesn't start its own line; Sidecar won't move or remove it.");
        return (lineStart, LineEndWithBreak(item.End));
    }

    // ---- text helpers ----

    private string ItemText(IReadOnlyList<KeyValuePair<string, object?>> item, int dashColumn, int contentOffset)
    {
        var sb = new StringBuilder();
        var first = true;
        foreach (var (key, value) in item)
        {
            if (value is null) continue;
            if (!first) sb.Append(Newline);
            sb.Append(first ? Indent(dashColumn) + "-" + Indent(contentOffset - 1) : Indent(dashColumn + contentOffset));
            sb.Append(key).Append(": ").Append(YamlScalar.Render(value));
            first = false;
        }
        if (first) throw new ArgumentException("An item needs at least one value.");
        return sb.ToString();
    }

    /// <summary>Puts text on a new line right after the line holding the end of some content, ahead of any trailing comments.</summary>
    private void InsertAfterContent(int contentEnd, string lines) => Insert(LineContentEnd(Math.Max(0, contentEnd - 1)), Newline + lines);

    private void AppendRootLine(string line)
    {
        var prefix = Text.Length == 0 || Text.EndsWith('\n') ? "" : Newline;
        Text = Text + prefix + line + Newline;
    }

    private int ColonAfter(YamlNodeInfo key)
    {
        var i = key.End;
        while (i < Text.Length && Text[i] is ' ' or '\t') i++;
        if (i >= Text.Length || Text[i] != ':') throw new YamlPatchException("Couldn't find the colon after a key.");
        return i + 1;
    }

    private int LineStart(int index)
    {
        var nl = index == 0 ? -1 : Text.LastIndexOf('\n', index - 1);
        return nl + 1;
    }

    private int LineContentEnd(int index)
    {
        var i = index;
        while (i < Text.Length && Text[i] is not '\r' and not '\n') i++;
        return i;
    }

    private int LineEndWithBreak(int contentEnd)
    {
        var i = LineContentEnd(Math.Max(0, contentEnd - 1));
        if (i < Text.Length && Text[i] == '\r') i++;
        if (i < Text.Length && Text[i] == '\n') i++;
        return i;
    }

    private int Column(int index) => index - LineStart(index);
    private bool IsBlank(int start, int end) => Text[start..end].All(c => c is ' ' or '\t');
    private static string Indent(int n) => new(' ', Math.Max(0, n));

    private void Replace(int start, int end, string with) => Text = Text[..start] + with + Text[end..];
    private void Insert(int at, string with) => Replace(at, at, with);
    private void RemoveRange(int start, int end) => Replace(start, end, "");

    [GeneratedRegex(@"^[ \t]*-[ \t]+$")]
    private static partial Regex DashPrefix();
}
