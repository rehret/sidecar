using System.IO.Compression;
using System.Text;
using Sidecar.Core.Config;
using Sidecar.Core.IO;
using Sidecar.Core.Lists;
using Sidecar.Core.Lists.Lookups;
using Sidecar.Core.Notes;
using Sidecar.Core.Reference;
using Sidecar.Core.Yaml;

namespace Sidecar.Core.Sharing;

/// <summary>
/// A game as its owner shares it: what it offers for the checkbox tree, and the .sidecar file written from what was ticked.
/// The file holds rewritten copies of the game's files, without apps and without the owner's own notes and dates.
/// </summary>
public sealed class GameShare
{
    private readonly string game;
    private readonly GameConfig config;
    private readonly IReadOnlyList<GoalListDefinition> lists;
    private readonly IReadOnlyList<ReferenceItem> references;
    private readonly IReadOnlyList<SharedExtension> extensions;

    private GameShare(string game, GameConfig config, IReadOnlyList<GoalListDefinition> lists, IReadOnlyList<ReferenceItem> references, IReadOnlyList<SharedExtension> extensions) =>
        (this.game, this.config, this.lists, this.references, this.extensions) = (game, config, lists, references, extensions);

    public string Name => config.Name;

    /// <param name="extensions">The store extensions on for this game, every-game ones included.</param>
    public static GameShare Read(string gameFolder, IReadOnlyList<SharedExtension> extensions)
    {
        if (GameLibrary.LoadGame(gameFolder) is not ReadableGame readable) throw new SharedGameException("Sidecar can't read this game's game.yaml, so it can't share it.");
        var lists = Directory.Exists(ListFiles.SharedLists(gameFolder))
            ? ListFiles.AllLists(gameFolder).Where(l => l.Shared && l.Readable).OrderBy(l => l.Name, StringComparer.CurrentCultureIgnoreCase).ToList()
            : [];
        var references = new ReferenceFiles(gameFolder, NoRecycleBin.Instance).Load().Items.Where(i => i is not FileCard { IsMissing: true }).ToList();
        return new GameShare(gameFolder, readable.Config, lists, references, extensions);
    }

    /// <summary>The parts this game has, each with what it holds. Kinds it has nothing of are left out.</summary>
    public IReadOnlyList<SharePart> Parts
    {
        get
        {
            var parts = new List<SharePart>
            {
                new(SharePartKind.Pages, config.Pages.Select((p, at) => new ShareItem(SharePartKind.Pages, at.ToString(), p.Title)).ToList(), false),
                new(SharePartKind.Lookups, config.Lookup.Select((l, at) => new ShareItem(SharePartKind.Lookups, at.ToString(), l.Name)).ToList(), false),
                new(SharePartKind.Pictures, new[] { GamePicture.Icon, GamePicture.Picture }.Where(n => GamePicture.Find(game, n) is not null).Select(n => new ShareItem(SharePartKind.Pictures, n, n)).ToList(), false),
                new(SharePartKind.Lists, lists.Select(l => new ShareItem(SharePartKind.Lists, l.File, l.Name)).ToList(), true),
                new(SharePartKind.Terms, new TermFile(game).Load().Terms.Select((t, at) => new ShareItem(SharePartKind.Terms, at.ToString(), t.Name)).ToList(), false),
                new(SharePartKind.Reference, references.Select((r, at) => new ShareItem(SharePartKind.Reference, at.ToString(), r.Name)).ToList(), true),
                new(SharePartKind.Notes, NoteFiles.List(NotesFolder).Select(n => new ShareItem(SharePartKind.Notes, Path.GetFileName(n), NoteFiles.Title(n))).ToList(), false),
                new(SharePartKind.Extensions, extensions.Select(e => new ShareItem(SharePartKind.Extensions, e.Id, e.Name)).ToList(), true),
            };
            return parts.Where(p => p.Items.Count > 0).ToList();
        }
    }

    private string NotesFolder => Path.Combine(game, GameLibrary.NotesFolderName);

    /// <summary>Writes the .sidecar file holding what was chosen.</summary>
    public void Write(string file, IReadOnlyCollection<ShareItem> chosen)
    {
        var files = Collect(chosen);
        var temporary = file + ".tmp";
        using (var stream = new FileStream(temporary, FileMode.Create, FileAccess.Write))
        using (var zip = new ZipArchive(stream, ZipArchiveMode.Create))
        {
            foreach (var (path, data) in files)
            {
                var entry = zip.CreateEntry(path, CompressionLevel.Optimal);
                using var to = entry.Open();
                to.Write(data);
            }
        }
        File.Move(temporary, file, overwrite: true);
    }

    /// <summary>The file's contents: each path inside it, with forward slashes, and its bytes.</summary>
    internal IReadOnlyDictionary<string, byte[]> Collect(IReadOnlyCollection<ShareItem> chosen)
    {
        bool Has(SharePartKind kind) => chosen.Any(c => c.Kind == kind);
        bool Picked(SharePartKind kind, string key) => chosen.Any(c => c.Kind == kind && c.Key == key);
        var files = new Dictionary<string, byte[]>(StringComparer.OrdinalIgnoreCase);
        var parts = new List<SharePartKind>();

        files[GameLibrary.GameFileName] = Encode(GameText(Has(SharePartKind.Pages), Has(SharePartKind.Lookups)));
        if (Has(SharePartKind.Pages)) parts.Add(SharePartKind.Pages);
        if (Has(SharePartKind.Lookups)) parts.Add(SharePartKind.Lookups);

        if (Has(SharePartKind.Pictures))
        {
            foreach (var name in new[] { GamePicture.Icon, GamePicture.Picture })
                if (Picked(SharePartKind.Pictures, name) && GamePicture.Find(game, name) is { } path) files[Path.GetFileName(path)] = File.ReadAllBytes(path);
            parts.Add(SharePartKind.Pictures);
        }

        var chosenLists = lists.Where(l => Picked(SharePartKind.Lists, l.File)).ToList();
        foreach (var list in chosenLists) files[$"{ListFiles.ListsFolder}/{list.File}{ListFiles.Extension}"] = Encode(ListText(list.Path));
        if (chosenLists.Count > 0) parts.Add(SharePartKind.Lists);

        if (Has(SharePartKind.Terms) && File.Exists(Path.Combine(game, TermFile.Name)))
        {
            files[TermFile.Name] = File.ReadAllBytes(Path.Combine(game, TermFile.Name));
            parts.Add(SharePartKind.Terms);
        }

        var chosenReferences = references.Where((_, at) => Picked(SharePartKind.Reference, at.ToString())).ToList();
        if (chosenReferences.Count > 0)
        {
            AddReference(files, chosenReferences);
            parts.Add(SharePartKind.Reference);
        }

        if (Has(SharePartKind.Notes))
        {
            foreach (var note in NoteFiles.List(NotesFolder))
                AddText(files, note, $"{GameLibrary.NotesFolderName}/{Path.GetFileName(note)}");
            parts.Add(SharePartKind.Notes);
        }

        var chosenExtensions = extensions.Where(e => Picked(SharePartKind.Extensions, e.Id)).ToList();
        if (chosenExtensions.Count > 0) parts.Add(SharePartKind.Extensions);

        var manifest = new ShareManifest
        {
            Format = ShareManifest.CurrentFormat,
            Name = config.Name,
            Process = string.IsNullOrWhiteSpace(config.Process) ? null : config.Process.Trim(),
            Parts = parts.Select(ShareManifest.NameOf).ToList(),
            Extensions = chosenExtensions.Select(e => new ShareManifest.ManifestExtension { Id = e.Id, Name = e.Name }).ToList(),
        };
        files[ShareManifest.FileName] = Encode(manifest.Write());
        return files;
    }

    /// <summary>game.yaml without its apps, and without pages or look-up sites that weren't ticked.</summary>
    private string GameText(bool pages, bool lookups)
    {
        var patcher = new YamlPatcher(Decode(File.ReadAllBytes(Path.Combine(game, GameLibrary.GameFileName))));
        patcher.Remove(["apps"]);
        if (!pages) patcher.Remove(["pages"]);
        if (!lookups) patcher.Remove(["lookup"]);
        return patcher.Text;
    }

    /// <summary>A list file without the owner's notes on its entries.</summary>
    private static string ListText(string path)
    {
        var patcher = new YamlPatcher(Decode(File.ReadAllBytes(path)));
        var count = patcher.Node(["entries"]) is { Kind: YamlNodeKind.Sequence } entries ? entries.Items.Count : 0;
        for (var at = 0; at < count; at++)
            if (patcher.Node(["entries", at]) is { Kind: YamlNodeKind.Mapping }) patcher.Remove(["entries", at, "notes"]);
        return patcher.Text;
    }

    /// <summary>reference.yaml holding only the chosen items, without notes or the dates they were added, and their files and pictures.</summary>
    private void AddReference(Dictionary<string, byte[]> files, IReadOnlyList<ReferenceItem> chosen)
    {
        var folder = Path.Combine(game, ReferenceFiles.FolderName);
        var patcher = new YamlPatcher("");
        foreach (var item in chosen)
        {
            if (item is FileCard file)
            {
                var path = Path.Combine(folder, file.File);
                var inside = $"{ReferenceFiles.FolderName}/{file.File}";
                if (file.IsMarkdown) AddText(files, path, inside);
                else files[inside] = ReferenceFiles.Read(path);
                if (!file.IsListed) continue;
            }
            if (item.Picture is { } picture && picture != ReferenceItem.NoPicture && File.Exists(Path.Combine(folder, ReferenceFiles.PicturesFolder, picture)))
                files[$"{ReferenceFiles.FolderName}/{ReferenceFiles.PicturesFolder}/{picture}"] = ReferenceFiles.Read(Path.Combine(folder, ReferenceFiles.PicturesFolder, picture));
            patcher.Append(["items"], SharedEntry(item));
        }
        if (patcher.Text.Length > 0) files[ReferenceFiles.IndexName] = Encode(patcher.Text);
    }

    /// <summary>An item as the shared reference.yaml has it: no notes and no date.</summary>
    internal static KeyValuePair<string, object?>[] SharedEntry(ReferenceItem item) =>
    [
        new("title", item.Title.Length > 0 ? item.Title : null),
        new("group", item.Groups.Count switch { 0 => null, 1 => item.Groups[0], _ => item.Groups }),
        new("tags", item.Tags.Count > 0 ? item.Tags : null),
        new("file", (item as FileCard)?.File),
        new("url", (item as WebPageCard)?.Url),
        new("source", (item as FileCard)?.Source),
        new("id", item.Id),
        new("includes", item.Includes.Count > 0 ? item.Includes : null),
        new("text", (item as WebPageCard)?.Text is { Length: > 0 } text ? text.Replace("\r\n", "\n") : null),
        new("picture", item.Picture),
    ];

    /// <summary>A Markdown text, with the pictures pasted into it.</summary>
    private static void AddText(Dictionary<string, byte[]> files, string path, string inside)
    {
        var data = ReferenceFiles.Read(path);
        files[inside] = data;
        var folder = Path.GetDirectoryName(path)!;
        var insideFolder = inside[..(inside.LastIndexOf('/') + 1)];
        foreach (var picture in PastedPictures.NamesIn(Decode(data)))
        {
            var picturePath = Path.Combine(folder, PastedPictures.FolderName, picture);
            if (File.Exists(picturePath)) files[$"{insideFolder}{PastedPictures.FolderName}/{picture}"] = ReferenceFiles.Read(picturePath);
        }
    }

    private static byte[] Encode(string text) => new UTF8Encoding(false).GetBytes(text);

    private static string Decode(byte[] data) => TextFile.Decode(data).Text;

    /// <summary>Nothing is deleted while sharing; reading reference items needs one anyway.</summary>
    private sealed class NoRecycleBin : IRecycleBin
    {
        public static readonly NoRecycleBin Instance = new();
        public void Delete(string path) => throw new InvalidOperationException("Sharing deletes nothing.");
        public void DeleteFolder(string path) => throw new InvalidOperationException("Sharing deletes nothing.");
    }
}
