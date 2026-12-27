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

    /// <summary>Card pictures, and pictures pasted into the texts, which share the folder.</summary>
    public const string PicturesFolder = PastedPictures.FolderName;

    public string IndexPath => Path.Combine(game, IndexName);
    public string Folder => Path.Combine(game, FolderName);
    public string PathOf(string file) => Path.Combine(Folder, file);

    public string PathOfPicture(string file) => Path.Combine(Folder, PicturesFolder, file);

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
        var ids = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        foreach (var (node, label) in ListFiles.Items(root, "items", "Item", problems))
        {
            var item = ItemOf(node);
            var title = TitleOf(node);
            var name = title.Length > 0 ? $"\"{title}\"" : label;
            if (item is FileCard { File: var file })
            {
                if (!IsBareName(file)) { problems.Add($"{name}: the file has to be a name in the {FolderName} folder, not \"{file}\"."); continue; }
                if (!files.Add(file)) { problems.Add($"{name}: {file} is in the index already."); continue; }
            }
            else if (item is not WebPageCard page || !GameLibrary.IsWebUrl(page.Url)) { problems.Add($"{name} needs a file, or an address that starts with http:// or https://."); continue; }
            if (item.AddedText.Length > 0 && item.Added is null) problems.Add($"{name}: a date looks like 2026-12-31.");
            if (item.Id is { } id && !ids.Add(id)) problems.Add($"{name}: another item has the id {id} too. Only the first one counts for what refers to it.");
            if (item is FileCard fileCard) item = fileCard with { IsMissing = !File.Exists(PathOf(fileCard.File)) };
            listed.Add(item);
        }
        var unlisted = FilesIn(Folder).Where(f => !files.Contains(f)).Order(StringComparer.CurrentCultureIgnoreCase)
            .Select(f => new FileCard(Path.GetFileNameWithoutExtension(f), f) { IsListed = false });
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

    private static string? TextIn(YamlNodeInfo node, string key) => ListFiles.Text(node, key)?.Trim() is { Length: > 0 } text ? text : null;

    private static string TitleOf(YamlNodeInfo node) => Names.Clean(TextIn(node, "title") ?? "");

    /// <summary>One name or a list of them.</summary>
    private static List<string> NamesIn(YamlNodeInfo node, string key)
    {
        var at = node.Kind == YamlNodeKind.Mapping ? node.FindKey(key) : -1;
        var value = at < 0 ? null : node.Entries[at].Value;
        return Cleaned(value is null ? [] : value.Kind == YamlNodeKind.Sequence ? value.Items.Select(i => i.Value) : [value.Value]);
    }

    private static IReadOnlyList<string> IncludesIn(YamlNodeInfo node) => ListFiles.Strings(node, "includes", "", []);

    /// <summary>The card an index entry describes: a file when it names one, even with an address too. Null when it has neither.</summary>
    private static ReferenceItem? ItemOf(YamlNodeInfo node)
    {
        var title = TitleOf(node);
        var added = TextIn(node, "added") ?? "";
        ReferenceItem? item = null;
        if (TextIn(node, "file") is { } file) item = new FileCard(title, file, TextIn(node, "source"), added);
        else if (TextIn(node, "url") is { } url) item = new WebPageCard(title, url, added) { Text = TextIn(node, "text") };
        return item is null ? null : item with
        {
            Groups = NamesIn(node, "group"),
            Tags = NamesIn(node, "tags"),
            Id = TextIn(node, "id"),
            Includes = IncludesIn(node),
            Notes = TextIn(node, "notes"),
            Picture = TextIn(node, "picture"),
        };
    }

    private static List<string> Cleaned(IEnumerable<string?> names) => names.Select(n => Names.Clean(n ?? "")).Where(n => n.Length > 0).DistinctBy(Names.Key).ToList();

    // ---- changing ----

    /// <param name="extension">With its dot.</param>
    public (string File, IReadOnlyList<FileChange> Done) AddFile(string title, string? group, string extension, byte[] data, string? source, DateOnly day, IReadOnlyList<string>? tags = null)
    {
        title = RequireTitle(title);
        RequireSource(source);
        RequireFolder();
        var file = FileNames.Unused(FileNames.FromTitle(title), extension, f => File.Exists(PathOf(f)) || Load().Items.Any(i => i is FileCard other && string.Equals(other.File, f, StringComparison.OrdinalIgnoreCase)));
        var done = Change([new FileChange(PathOf(file), null, data)],
            p => p.Append(["items"], Entry(new FileCard(title, file, source, Day.Text(day)) { Groups = GroupsOf(group), Tags = Cleaned(tags ?? []) })));
        return (file, done);
    }

    public IReadOnlyList<FileChange> AddPage(string title, string? group, string url, DateOnly day, string? text = null, IReadOnlyList<string>? tags = null)
    {
        if (!GameLibrary.IsWebUrl(url)) throw new ArgumentException("An address starts with http:// or https://.");
        var item = new WebPageCard(RequireTitle(title), url, Day.Text(day)) { Groups = GroupsOf(group), Tags = Cleaned(tags ?? []), Text = Filled(text) };
        return Change([], p => p.Append(["items"], Entry(item)));
    }

    /// <summary>Changes an item's title, group and source. One with several groups keeps them all: this version can't show which to change.</summary>
    /// <param name="url">A web page's new address, or null to keep the one it has.</param>
    /// <param name="tags">All its tags, or null to keep the ones it has.</param>
    public IReadOnlyList<FileChange> Update(ReferenceItem item, string title, string? group, string? source, string? url = null, IReadOnlyList<string>? tags = null)
    {
        var wanted = tags is null ? item.Tags : Cleaned(tags);
        var page = item as WebPageCard;
        // Only a web page has an address to change.
        var newUrl = page is null ? null : url?.Trim() ?? page.Url;
        if (page is not null && newUrl != page.Url && !GameLibrary.IsWebUrl(newUrl)) throw new ArgumentException("An address starts with http:// or https://.");
        var file = item as FileCard;
        title = RequireTitle(title);
        var groups = GroupsOf(group);
        if (item.Groups.Count > 1)
        {
            if (!groups.SequenceEqual(item.Groups) && group is not null) throw new ArgumentException($"\"{item.Name}\" is in several groups. Sidecar can't change that yet; {IndexName} can be edited by hand.");
            groups = [.. item.Groups];
        }
        // Only a file has a source.
        if (file is not null && source != file.Source) RequireSource(source);
        return Change([], p =>
        {
            if (file is { IsListed: false }) { RequireUnlisted(p, file); p.Append(["items"], Entry(file with { Title = title, Groups = groups, Tags = wanted, Source = source })); return; }
            var at = Find(p, item);
            if (title != item.Title) p.Set(["items", at, "title"], title);
            if (!groups.SequenceEqual(item.Groups)) SetOrClear(p, at, "group", groups.FirstOrDefault());
            if (!wanted.SequenceEqual(item.Tags)) SetNames(p, at, "tags", wanted);
            if (file is not null && source != file.Source) SetOrClear(p, at, "source", source);
            if (page is not null && newUrl != page.Url) p.Set(["items", at, "url"], newUrl!);
        });
    }

    /// <summary>Writes what differs between an item as it was read and as it should be.</summary>
    public IReadOnlyList<FileChange> Set(ReferenceItem item, ReferenceItem wanted) => Change([], p =>
    {
        if (item is FileCard { IsListed: false } unlisted) { RequireUnlisted(p, unlisted); p.Append(["items"], Entry(wanted)); return; }
        var at = Find(p, item);
        if (wanted.Id != item.Id) SetOrClear(p, at, "id", wanted.Id);
        if (!wanted.Tags.SequenceEqual(item.Tags)) SetNames(p, at, "tags", wanted.Tags);
        if (!wanted.Includes.SequenceEqual(item.Includes)) SetNames(p, at, "includes", wanted.Includes);
        if (Filled(wanted.Notes) != item.Notes) SetOrClear(p, at, "notes", Filled(wanted.Notes));
        if (wanted is WebPageCard { Text: var text } && Filled(text) != (item as WebPageCard)?.Text) SetOrClear(p, at, "text", Filled(text));
        if (wanted.Picture != item.Picture) SetOrClear(p, at, "picture", wanted.Picture);
    });

    private static string? Filled(string? text) => string.IsNullOrWhiteSpace(text) ? null : text.Trim().Replace("\r\n", "\n");

    private static void SetNames(YamlPatcher p, int at, string key, IReadOnlyList<string> names)
    {
        object[] path = ["items", at, key];
        if (names.Count > 0) { p.Set(path, names); return; }
        // On the line with the list dash it stays, as [].
        try { p.Remove(path); }
        catch (YamlPatchException) { p.Set(path, names); }
    }

    /// <summary>Keeps a picture someone chose for an item. The one it had goes to the Recycle Bin.</summary>
    public IReadOnlyList<FileChange> SetPicture(ReferenceItem item, string extension, byte[] data)
    {
        var file = FileNames.Unused(FileNames.FromTitle(item.Name), extension, f => File.Exists(PathOfPicture(f)));
        return Change([new FileChange(PathOfPicture(file), null, data), .. ChosenPicture(item)], Pointing(item, file));
    }

    /// <summary>Goes back to the picture Sidecar takes, or with <see cref="ReferenceItem.NoPicture"/> to none.</summary>
    public IReadOnlyList<FileChange> SetPicture(ReferenceItem item, string? picture) => Change(ChosenPicture(item), Pointing(item, picture));

    private static Action<YamlPatcher> Pointing(ReferenceItem item, string? picture) => p =>
    {
        if (item is FileCard { IsListed: false } unlisted) { RequireUnlisted(p, unlisted); p.Append(["items"], Entry(unlisted with { Picture = picture })); }
        else SetOrClear(p, Find(p, item), "picture", picture);
    };

    /// <summary>The file of a picture that was chosen, to take away.</summary>
    private List<FileChange> ChosenPicture(ReferenceItem item) =>
        item.Picture is { } file && file != ReferenceItem.NoPicture && IsBareName(file) && File.Exists(PathOfPicture(file))
        && Load().Items.Count(i => string.Equals(i.Picture, file, StringComparison.OrdinalIgnoreCase)) < 2 ? [new FileChange(PathOfPicture(file), Read(PathOfPicture(file)), null)] : [];

    /// <summary>The item's id, giving it one when it has none yet.</summary>
    /// <param name="taken">Whether something mentions an id that no item has: it must not come to mean another one.</param>
    public string IdFor(ReferenceItem item, Func<string, bool> taken)
    {
        if (item.Id is { } id) return id;
        var all = Load().Items;
        var made = Slug.Unique(item.Name, i => taken(i) || all.Any(o => Same(o.Id, i) || o.Includes.Any(x => Same(x, i))), fallback: "card");
        Set(item, item with { Id = made });
        return made;
    }

    private static bool Same(string? a, string? b) => string.Equals(a, b, StringComparison.OrdinalIgnoreCase);

    /// <summary>Gives a group another name in every item that has it. Taking a name that's in use joins the two.</summary>
    public IReadOnlyList<FileChange> RenameGroup(string from, string to)
    {
        to = Names.Clean(to);
        if (to.Length == 0) throw new ArgumentException("A group needs a name.");
        return Change([], p =>
        {
            foreach (var (node, i) in EntryNodes(p).Select((node, i) => (node, i)))
            {
                var had = NamesIn(node, "group");
                if (!had.Any(g => Names.Same(g, from))) continue;
                var groups = had.Select(g => Names.Same(g, from) ? to : g).DistinctBy(Names.Key).ToList();
                p.Set(["items", i, "group"], groups.Count == 1 ? groups[0] : groups);
            }
        });
    }

    /// <summary>The same for a tag.</summary>
    public IReadOnlyList<FileChange> RenameTag(string from, string to)
    {
        to = Names.Clean(to);
        if (to.Length == 0) throw new ArgumentException("A tag needs a name.");
        return Change([], p =>
        {
            foreach (var (node, i) in EntryNodes(p).Select((node, i) => (node, i)))
            {
                var tags = NamesIn(node, "tags");
                if (tags.Any(t => Names.Same(t, from))) SetNames(p, i, "tags", Cleaned(tags.Select(t => Names.Same(t, from) ? to : t)));
            }
        });
    }

    /// <summary>Puts other contents in an item's place. Of another kind, they get a file of their own.</summary>
    public IReadOnlyList<FileChange> Replace(ReferenceItem item, string extension, byte[] data)
    {
        if (item is not FileCard { File: var old } fileCard) throw new ArgumentException("A web page has no file to replace.");
        var before = File.Exists(PathOf(old)) ? Read(PathOf(old)) : null;
        if (before is not null && Path.GetExtension(old).Equals(extension, StringComparison.OrdinalIgnoreCase)) return Change([new FileChange(PathOf(old), before, data)], null, recycleOld: true);
        var file = FileNames.Unused(Path.GetFileNameWithoutExtension(old), extension, f => File.Exists(PathOf(f)) || Load().Items.Any(i => i is FileCard other && other.File != old && string.Equals(other.File, f, StringComparison.OrdinalIgnoreCase)));
        List<FileChange> files = [new(PathOf(file), null, data)];
        if (before is not null) files.Add(new(PathOf(old), before, null));
        return Change(files, fileCard.IsListed ? p => p.Set(["items", Find(p, item), "file"], file) : null);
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
        return Change([], p => { RequireUnlisted(p, new FileCard("", file)); p.Set(["items", Find(p, item), "file"], file); });
    }

    /// <summary>Takes an item out, also from what includes it. Its file goes to the Recycle Bin.</summary>
    public IReadOnlyList<FileChange> Delete(ReferenceItem item)
    {
        var path = item is FileCard fileCard ? PathOf(fileCard.File) : null;
        List<FileChange> files = [.. ChosenPicture(item)];
        if (path is not null && File.Exists(path)) files.Add(new FileChange(path, Read(path), null));
        return Change(files, item is FileCard { IsListed: false } ? null : p =>
        {
            p.Remove(["items", Find(p, item)]);
            if (item.Id is not { } id) return;
            foreach (var (node, i) in EntryNodes(p).Select((node, i) => (node, i)))
            {
                var includes = IncludesIn(node);
                if (includes.Any(x => Same(x, id))) SetNames(p, i, "includes", includes.Where(x => !Same(x, id)).ToList());
            }
        });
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
        if (data is not null)
        {
            Directory.CreateDirectory(Path.GetDirectoryName(path)!);
            WholeFile.Write(path, data);
        }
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

    private static void RequireUnlisted(YamlPatcher p, FileCard item)
    {
        if (Entries(p).Any(i => i is FileCard listed && string.Equals(listed.File, item.File, StringComparison.OrdinalIgnoreCase))) throw new GameChangedException();
    }

    /// <summary>Asking the patcher for a node reads all of the text, so this asks once.</summary>
    private static List<YamlNodeInfo> EntryNodes(YamlPatcher p) => p.Node(["items"]) is { Kind: YamlNodeKind.Sequence } list ? list.Items.ToList() : [];

    /// <summary>The index's entries in order; null where one is neither a file nor a page.</summary>
    private static List<ReferenceItem?> Entries(YamlPatcher p) => EntryNodes(p).Select(ItemOf).ToList();

    private static int Find(YamlPatcher p, ReferenceItem item)
    {
        var at = Entries(p).FindLastIndex(i => i is not null && i.IsSameEntry(item));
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
        [new("title", item.Title), new("group", item.Groups.Count switch { 0 => null, 1 => item.Groups[0], _ => item.Groups }), new("tags", item.Tags.Count > 0 ? item.Tags : null), new("file", (item as FileCard)?.File), new("url", (item as WebPageCard)?.Url), new("source", (item as FileCard)?.Source), new("added", item.AddedText.Length > 0 ? item.AddedText : null),
            new("id", item.Id), new("includes", item.Includes.Count > 0 ? item.Includes : null), new("notes", Filled(item.Notes)), new("text", Filled((item as WebPageCard)?.Text)), new("picture", item.Picture)];
}
