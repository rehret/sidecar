using Sidecar.Core.Config;
using Sidecar.Core.IO;
using Sidecar.Core.Lists;
using Sidecar.Core.Notes;
using Sidecar.Core.Yaml;

namespace Sidecar.Core.Reference;

/// <summary>
/// Reads and changes a game's reference material: reference.yaml is the index, and the files are in reference/ beside it.
/// Entries are found by their whole content in the index as it is at that moment; one that changed elsewhere isn't touched.
/// Every change returns what it did to which file, for <see cref="Undo"/>.
/// </summary>
public sealed class ReferenceFiles(string game, IRecycleBin recycleBin)
{
    public const string IndexName = "reference.yaml", FolderName = "reference";

    public string IndexPath => Path.Combine(game, IndexName);
    public string Folder => Path.Combine(game, FolderName);
    public string PathOf(string file) => Path.Combine(Folder, file);

    // ---- reading ----

    public ReferenceCollection Load()
    {
        var problems = new List<string>();
        foreach (var other in Directory.Exists(game) ? Directory.GetFiles(game, "reference*.y*ml").Select(f => Path.GetFileName(f)!).Order().ToArray() : [])
            if (!other.Equals(IndexName, StringComparison.OrdinalIgnoreCase)) problems.Add($"There's also a {other} in the game's folder. Sidecar only reads {IndexName}.");

        var readable = true;
        var root = File.Exists(IndexPath) ? ListFiles.Read(IndexPath, problems, out readable) : null;
        if (!readable) return new ReferenceCollection([], problems, false);

        var listed = new List<ReferenceItem>();
        var files = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        foreach (var (node, label) in ListFiles.Items(root, "items", "Item", problems))
        {
            var item = ItemOf(node);
            var name = item.Title.Length > 0 ? $"\"{item.Title}\"" : label;
            if (item.File is { } file)
            {
                if (!IsBareName(file)) { problems.Add($"{name}: the file has to be a name in the {FolderName} folder, not \"{file}\"."); continue; }
                if (!files.Add(file)) { problems.Add($"{name}: {file} is in the index already."); continue; }
            }
            else if (!GameLibrary.IsWebUrl(item.Url)) { problems.Add($"{name} needs a file, or an address that starts with http:// or https://."); continue; }
            if (item.AddedText.Length > 0 && item.Added is null) problems.Add($"{name}: a date looks like 2026-12-31.");
            listed.Add(item with { IsMissing = item.File is not null && !File.Exists(PathOf(item.File)) });
        }
        var unlisted = FilesIn(Folder).Where(f => !files.Contains(f)).Order(StringComparer.CurrentCultureIgnoreCase)
            .Select(f => new ReferenceItem(Path.GetFileNameWithoutExtension(f), f) { IsListed = false });
        var latestFirst = listed.Select((item, at) => (item, at)).OrderByDescending(i => i.item.Added ?? DateOnly.MinValue).ThenByDescending(i => i.at).Select(i => i.item);
        return new ReferenceCollection([.. latestFirst, .. unlisted], problems);
    }

    /// <summary>A file's bytes, also while another program has it open.</summary>
    public static byte[] Read(string path)
    {
        using var file = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete);
        using var data = new MemoryStream();
        file.CopyTo(data);
        return data.ToArray();
    }

    private static IEnumerable<string> FilesIn(string folder) => !Directory.Exists(folder) ? [] :
        new DirectoryInfo(folder).EnumerateFiles().Where(f => (f.Attributes & (FileAttributes.Hidden | FileAttributes.System)) == 0
            && !f.Name.StartsWith('.') && !f.Name.StartsWith("~$") && !f.Extension.Equals(".tmp", StringComparison.OrdinalIgnoreCase)).Select(f => f.Name);

    private static bool IsBareName(string file) => file is not ("." or "..") && file.IndexOfAny([.. Path.GetInvalidFileNameChars(), '/', '\\', ':']) < 0 && file == file.TrimEnd('.', ' ');

    private static ReferenceItem ItemOf(YamlNodeInfo node)
    {
        string? Text(string key) => ListFiles.Text(node, key)?.Trim() is { Length: > 0 } text ? text : null;
        var at = node.Kind == YamlNodeKind.Mapping ? node.FindKey("group") : -1;
        var group = at < 0 ? null : node.Entries[at].Value;
        var names = group is null ? [] : group.Kind == YamlNodeKind.Sequence ? group.Items.Select(i => i.Value) : [group.Value];
        return new ReferenceItem(Names.Clean(Text("title") ?? ""), Text("file"), Text("url"), Text("source"), Text("added") ?? "")
        {
            Groups = names.Select(n => Names.Clean(n ?? "")).Where(n => n.Length > 0).DistinctBy(Names.Key).ToList(),
        };
    }

    // ---- changing ----

    /// <param name="extension">With its dot.</param>
    public (string File, IReadOnlyList<FileChange> Done) AddFile(string title, string? group, string extension, byte[] data, string? source, DateOnly day)
    {
        title = RequireTitle(title);
        RequireSource(source);
        RequireFolder();
        var file = FileNames.Unused(FileNames.FromTitle(title), extension, f => File.Exists(PathOf(f)) || Load().Items.Any(i => string.Equals(i.File, f, StringComparison.OrdinalIgnoreCase)));
        var done = Change([new FileChange(PathOf(file), null, data)],
            p => p.Append(["items"], Entry(new ReferenceItem(title, file, null, source, Day.Text(day)) { Groups = GroupsOf(group) })));
        return (file, done);
    }

    public IReadOnlyList<FileChange> AddPage(string title, string? group, string url, DateOnly day)
    {
        if (!GameLibrary.IsWebUrl(url)) throw new ArgumentException("An address starts with http:// or https://.");
        var item = new ReferenceItem(RequireTitle(title), null, url, null, Day.Text(day)) { Groups = GroupsOf(group) };
        return Change([], p => p.Append(["items"], Entry(item)));
    }

    /// <summary>Changes an item's title, group and source. One with several groups keeps them all: this version can't show which to change.</summary>
    public IReadOnlyList<FileChange> Update(ReferenceItem item, string title, string? group, string? source)
    {
        title = RequireTitle(title);
        var groups = GroupsOf(group);
        if (item.Groups.Count > 1)
        {
            if (!groups.SequenceEqual(item.Groups) && group is not null) throw new ArgumentException($"\"{item.Name}\" is in several groups. Sidecar can't change that yet; {IndexName} can be edited by hand.");
            groups = [.. item.Groups];
        }
        if (source != item.Source) RequireSource(source);
        return Change([], p =>
        {
            if (!item.IsListed) { RequireUnlisted(p, item); p.Append(["items"], Entry(item with { Title = title, Groups = groups, Source = source })); return; }
            var at = Find(p, item);
            if (title != item.Title) p.Set(["items", at, "title"], title);
            if (!groups.SequenceEqual(item.Groups)) SetOrClear(p, at, "group", groups.FirstOrDefault());
            if (source != item.Source) SetOrClear(p, at, "source", source);
        });
    }

    /// <summary>Gives a group another name in every item that has it. Taking a name that's in use joins the two.</summary>
    public IReadOnlyList<FileChange> RenameGroup(string from, string to)
    {
        to = Names.Clean(to);
        if (to.Length == 0) throw new ArgumentException("A group needs a name.");
        return Change([], p =>
        {
            foreach (var (item, i) in Entries(p).Select((item, i) => (item, i)))
            {
                if (!item.Groups.Any(g => Names.Same(g, from))) continue;
                var groups = item.Groups.Select(g => Names.Same(g, from) ? to : g).DistinctBy(Names.Key).ToList();
                p.Set(["items", i, "group"], groups.Count == 1 ? groups[0] : groups);
            }
        });
    }

    /// <summary>Puts other contents in an item's place. Of another kind, they get a file of their own.</summary>
    public IReadOnlyList<FileChange> Replace(ReferenceItem item, string extension, byte[] data)
    {
        if (item.File is not { } old) throw new ArgumentException("A web page has no file to replace.");
        var before = File.Exists(PathOf(old)) ? Read(PathOf(old)) : null;
        if (before is not null && Path.GetExtension(old).Equals(extension, StringComparison.OrdinalIgnoreCase)) return Change([new FileChange(PathOf(old), before, data)], null, recycleOld: true);
        var file = FileNames.Unused(Path.GetFileNameWithoutExtension(old), extension, f => File.Exists(PathOf(f)) || Load().Items.Any(i => i.File != old && string.Equals(i.File, f, StringComparison.OrdinalIgnoreCase)));
        List<FileChange> files = [new(PathOf(file), null, data)];
        if (before is not null) files.Add(new(PathOf(old), before, null));
        return Change(files, item.IsListed ? p => p.Set(["items", Find(p, item), "file"], file) : null);
    }

    /// <summary>Writes a file that's open here, unless it changed since it was read.</summary>
    public IReadOnlyList<FileChange> Save(string file, byte[] before, byte[] after)
    {
        if (!File.Exists(PathOf(file)) || !Read(PathOf(file)).AsSpan().SequenceEqual(before)) throw new GameChangedException();
        return Change([new FileChange(PathOf(file), before, after)], null);
    }

    /// <summary>For an item whose file was renamed outside Sidecar: points it at a file that's in the folder but not in the index.</summary>
    public IReadOnlyList<FileChange> Reattach(ReferenceItem item, string file)
    {
        if (!IsBareName(file) || !File.Exists(PathOf(file))) throw new GameChangedException();
        return Change([], p => { RequireUnlisted(p, new ReferenceItem("", file)); p.Set(["items", Find(p, item), "file"], file); });
    }

    /// <summary>Takes an item out. Its file goes to the Recycle Bin.</summary>
    public IReadOnlyList<FileChange> Delete(ReferenceItem item)
    {
        var path = item.File is null ? null : PathOf(item.File);
        return Change(path is not null && File.Exists(path) ? [new FileChange(path, Read(path), null)] : [], item.IsListed ? p => p.Remove(["items", Find(p, item)]) : null);
    }

    /// <summary>Puts the files back as they were, if nothing else has changed them since.</summary>
    public void Undo(IReadOnlyList<FileChange> done)
    {
        RequireFolder();
        if (done.Any(c => !Current(c.Path).SameAs(c.After))) throw new GameChangedException();
        Apply(done.Reverse().Select(c => new FileChange(c.Path, c.After, c.Before)).ToList());
    }

    /// <summary>Changes the files, then the index. Files only go to the Recycle Bin once the index no longer has them.</summary>
    private List<FileChange> Change(IReadOnlyList<FileChange> files, Action<YamlPatcher>? edit, bool recycleOld = false)
    {
        RequireFolder();
        if (Load() is { Readable: false } broken) throw new IOException($"{broken.Problems[^1]} Fix that first; nothing was changed.");
        List<FileChange> changes = [.. files.Where(f => f.After is not null)];
        if (edit is not null)
        {
            var (before, after) = YamlFile.Preview(IndexPath, edit);
            if (!before.SameAs(after)) changes.Add(new FileChange(IndexPath, before, after));
        }
        changes.AddRange(files.Where(f => f.After is null));
        Apply(changes, recycleOld);
        return changes;
    }

    /// <summary>All of it, or none: what was done before something fails is put back.</summary>
    /// <param name="recycleOld">What a file held goes to the Recycle Bin. For other contents, not for a change in them.</param>
    private void Apply(IReadOnlyList<FileChange> changes, bool recycleOld = false)
    {
        var done = new Stack<FileChange>();
        try
        {
            foreach (var change in changes)
            {
                if (recycleOld && change is { Before: not null, After: not null } && File.Exists(change.Path))
                {
                    recycleBin.Delete(change.Path);
                    done.Push(change);   // gone already, so it has to be put back when the new one can't be written
                    Put(change.Path, change.After);
                    continue;
                }
                Put(change.Path, change.After);
                done.Push(change);
            }
        }
        catch
        {
            foreach (var change in done)
                try { Put(change.Path, change.Before); }
                catch (Exception e) when (e is IOException or UnauthorizedAccessException or OperationCanceledException) { }   // the first failure is the one to report
            throw;
        }
    }

    private void Put(string path, byte[]? data)
    {
        if (data is not null) WholeFile.Write(path, data);
        else if (File.Exists(path)) recycleBin.Delete(path);
    }

    private static byte[]? Current(string path) => File.Exists(path) ? Read(path) : null;

    /// <summary>Writing into a folder that was renamed or deleted elsewhere would bring it back.</summary>
    private void RequireFolder()
    {
        if (!Directory.Exists(game)) throw new DirectoryNotFoundException("The game's folder no longer exists; nothing was changed.");
    }

    private static string RequireTitle(string title) => Names.Clean(title) is { Length: > 0 } clean ? clean : throw new ArgumentException("Give it a title first.");

    private static void RequireSource(string? source)
    {
        if (source is not null && !GameLibrary.IsWebUrl(source)) throw new ArgumentException("Where it came from has to be an address that starts with http:// or https://.");
    }

    private static List<string> GroupsOf(string? group) => Names.Clean(group ?? "") is { Length: > 0 } name ? [name] : [];

    private static void RequireUnlisted(YamlPatcher p, ReferenceItem item)
    {
        if (Entries(p).Any(i => string.Equals(i.File, item.File, StringComparison.OrdinalIgnoreCase))) throw new GameChangedException();
    }

    /// <summary>Asking the patcher for a node reads all of the text, so this asks once.</summary>
    private static List<ReferenceItem> Entries(YamlPatcher p) => p.Node(["items"]) is { Kind: YamlNodeKind.Sequence } list ? list.Items.Select(ItemOf).ToList() : [];

    private static int Find(YamlPatcher p, ReferenceItem item)
    {
        var at = Entries(p).FindLastIndex(i => i.IsSameEntry(item));
        return at >= 0 ? at : throw new GameChangedException();
    }

    private static void SetOrClear(YamlPatcher p, int at, string key, string? value)
    {
        object[] path = ["items", at, key];
        if (value is not null) { p.Set(path, value); return; }
        // On the line with the list dash it stays, as "".
        try { p.Remove(path); }
        catch (YamlPatchException) { p.Set(path, ""); }
    }

    private static KeyValuePair<string, object?>[] Entry(ReferenceItem item) =>
        [new("title", item.Title), new("group", item.Groups.Count switch { 0 => null, 1 => item.Groups[0], _ => item.Groups }), new("file", item.File), new("url", item.Url), new("source", item.Source), new("added", item.AddedText.Length > 0 ? item.AddedText : null)];
}
