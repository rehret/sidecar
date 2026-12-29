using Sidecar.Core.Config;
using Sidecar.Core.IO;
using Sidecar.Core.Lists;
using Sidecar.Core.Lists.Goals;
using Sidecar.Core.Lists.Lookups;
using Sidecar.Core.Notes;
using Sidecar.Core.Reference;
using Sidecar.Core.Yaml;

namespace Sidecar.Core.Sharing;

/// <summary>
/// A shared game coming into one of the person's games, or into a new one. The game it comes into wins whenever
/// both have something: a merge only adds, and never changes or removes what's there.
/// </summary>
public sealed class GameMerge
{
    private readonly SharedGame shared;
    private readonly string configFolder;
    private readonly Func<string, bool> isInstalled;
    private readonly GameConfig sharedConfig;
    private readonly IReadOnlyList<GoalListDefinition> sharedLists;
    private readonly IReadOnlyList<ReferenceItem> sharedReferences;
    private readonly IReadOnlyList<Term> sharedTerms;
    private readonly IReadOnlyList<string> sharedNotes;

    /// <param name="target">The folder name of the game it comes into, or null for a new game.</param>
    /// <param name="isInstalled">Whether the person has an extension, by its store id, on or off.</param>
    public GameMerge(SharedGame shared, string configFolder, string? target, Func<string, bool> isInstalled)
    {
        (this.shared, this.configFolder, Target, this.isInstalled) = (shared, configFolder, target, isInstalled);
        var known = shared.Manifest.KnownParts;
        bool Has(SharePartKind kind) => known.Contains(kind);
        sharedReferences = Has(SharePartKind.Reference) ? new ReferenceFiles(shared.Folder, NothingDeleted.Instance).Load().Items.Where(i => i is not FileCard { IsMissing: true }).ToList() : [];
        var config = (GameLibrary.LoadGame(shared.Folder) as ReadableGame)?.Config ?? new GameConfig();
        sharedConfig = new GameConfig
        {
            Name = config.Name,
            Process = shared.Manifest.Process ?? config.Process,
            // A page pinned to a card the file doesn't hold has nothing to show.
            Pages = Has(SharePartKind.Pages) ? config.Pages.Where(p => p.Url.Trim().Length > 0 || sharedReferences.Any(r => ReferenceMatch.SameId(r.Id, p.Card))).ToList() : [],
            Lookup = Has(SharePartKind.Lookups) ? config.Lookup : [],
        };
        var listFolder = ListFiles.SharedLists(shared.Folder);
        sharedLists = Has(SharePartKind.Lists) && Directory.Exists(listFolder)
            ? Directory.EnumerateFiles(listFolder, "*" + ListFiles.Extension).Select(p => ListFiles.LoadList(p, shared: true)).Where(l => l.Readable).OrderBy(l => l.Name, StringComparer.CurrentCultureIgnoreCase).ToList()
            : [];
        sharedTerms = Has(SharePartKind.Terms) ? new TermFile(shared.Folder).Load().Terms : [];
        sharedNotes = Has(SharePartKind.Notes) ? NoteFiles.List(Path.Combine(shared.Folder, GameLibrary.NotesFolderName)) : [];
    }

    /// <summary>What was ticked but couldn't come in, in words, after <see cref="Apply"/>.</summary>
    public List<string> Skipped { get; } = [];

    /// <summary>The folder name of the game it comes into; null for a new game.</summary>
    public string? Target { get; }

    private string? TargetPath => Target is null ? null : Path.Combine(GameLibrary.GamesFolder(configFolder), Target);

    /// <summary>What the file holds, with what the game already has marked.</summary>
    public IReadOnlyList<SharePart> Parts
    {
        get
        {
            var here = Here.Read(TargetPath);
            var match = new ReferenceMatch(sharedReferences, here, shared.Folder);
            var parts = new List<SharePart>
            {
                new(SharePartKind.Pages, sharedConfig.Pages.Select((p, at) => Item(SharePartKind.Pages, at, p.Title, here.HasPage(p, match))).ToList(), false),
                new(SharePartKind.Lookups, sharedConfig.Lookup.Select((l, at) => Item(SharePartKind.Lookups, at, l.Name, here.HasLookup(l))).ToList(), false),
                new(SharePartKind.Pictures, SharedPictures().Select(n => new ShareItem(SharePartKind.Pictures, n, n) { IsAlreadyHere = here.HasPicture(n) }).ToList(), false),
                new(SharePartKind.Lists, sharedLists.Select(l => new ShareItem(SharePartKind.Lists, l.File, l.Name) { IsAlreadyHere = !here.WouldGain(l, match) }).ToList(), true),
                new(SharePartKind.Terms, sharedTerms.Select((t, at) => Item(SharePartKind.Terms, at, t.Name, here.HasTerm(t, SiteFor(t, here)))).ToList(), false),
                new(SharePartKind.Reference, sharedReferences.Select((r, at) => Item(SharePartKind.Reference, at, r.Name, match.Find(r) is not null)).ToList(), true),
                new(SharePartKind.Notes, sharedNotes.Select(n => new ShareItem(SharePartKind.Notes, Path.GetFileName(n), NoteFiles.Title(n)) { IsAlreadyHere = here.HasNote(n) }).ToList(), false),
                new(SharePartKind.Extensions, shared.Manifest.KnownParts.Contains(SharePartKind.Extensions)
                    ? shared.Manifest.SharedExtensions.Select(e => new ShareItem(SharePartKind.Extensions, e.Id, e.Name) { IsAlreadyHere = isInstalled(e.Id) }).ToList()
                    : [], true),
            };
            return parts.Where(p => p.Items.Count > 0).ToList();
        }
    }

    private static ShareItem Item(SharePartKind kind, int at, string label, bool here) => new(kind, at.ToString(), label) { IsAlreadyHere = here };

    private IEnumerable<string> SharedPictures() =>
        shared.Manifest.KnownParts.Contains(SharePartKind.Pictures)
            ? new[] { GamePicture.Icon, GamePicture.Picture }.Where(n => GamePicture.Find(shared.Folder, n) is not null)
            : [];

    /// <summary>
    /// Adds what was ticked. Things already there are skipped even when ticked. Returns the folder name of the game,
    /// which is new when <see cref="Target"/> is null. Extensions aren't added here; they come from the store.
    /// </summary>
    public string Apply(IReadOnlyCollection<ShareItem> chosen, DateOnly today)
    {
        bool Picked(SharePartKind kind, string key) => chosen.Any(c => c.Kind == kind && c.Key == key);
        var editor = new GameEditor(configFolder, NothingDeleted.Instance);
        var folder = Target ?? CreateGame(editor);
        var game = Path.Combine(GameLibrary.GamesFolder(configFolder), folder);
        var here = Here.Read(game);
        var match = new ReferenceMatch(sharedReferences, here, shared.Folder);
        var references = new ReferenceFiles(game, NothingDeleted.Instance);
        var ids = new IdMap(match, sharedReferences.Where((_, at) => Picked(SharePartKind.Reference, at.ToString())).ToList(), here, references);

        AddReference(game, here, match, ids, chosen, today);
        foreach (var (page, at) in sharedConfig.Pages.Select((p, at) => (p, at)))
            if (Picked(SharePartKind.Pages, at.ToString()) && !here.HasPage(page, match)) AddPage(editor, folder, page, ids);
        foreach (var (lookup, at) in sharedConfig.Lookup.Select((l, at) => (l, at)))
            if (Picked(SharePartKind.Lookups, at.ToString()) && !here.HasLookup(lookup)) AddLookup(game, lookup);
        here = Here.Read(game);   // the look-up sites just added name the terms' sites
        foreach (var name in SharedPictures())
            if (Picked(SharePartKind.Pictures, name) && !here.HasPicture(name)) File.Copy(GamePicture.Find(shared.Folder, name)!, Path.Combine(game, Path.GetFileName(GamePicture.Find(shared.Folder, name)!)));
        foreach (var list in sharedLists)
            if (Picked(SharePartKind.Lists, list.File)) AddList(game, list, ids);
        foreach (var (term, at) in sharedTerms.Select((t, at) => (t, at)))
            if (Picked(SharePartKind.Terms, at.ToString()) && SiteFor(term, here) is var site && !here.HasTerm(term, site)) new TermFile(game).Keep(term with { Site = site });
        foreach (var note in sharedNotes)
            if (Picked(SharePartKind.Notes, Path.GetFileName(note)) && !here.HasNote(note)) AddNote(game, note);
        return folder;
    }

    private string CreateGame(GameEditor editor)
    {
        var folder = editor.CreateGame(shared.Name);
        if (!string.IsNullOrWhiteSpace(sharedConfig.Process)) editor.SetProcess(folder, sharedConfig.Process);
        return folder;
    }

    /// <summary>A page pinned to a card that isn't coming along has nothing to show, so it's left out.</summary>
    private void AddPage(GameEditor editor, string folder, PageConfig page, IdMap ids)
    {
        var card = page.Card is { } id ? ids.Find(id) : null;
        if (page.Url.Trim().Length == 0 && card is null)
        {
            Skipped.Add($"Left out the page {page.Title}: it shows a reference card that wasn't ticked.");
            return;
        }
        editor.AddPage(folder, new PageConfig { Title = page.Title, Url = page.Url, Card = card });
    }

    /// <summary>A name the game uses for another site gets a number, since terms find their site by name.</summary>
    private static void AddLookup(string game, LookupConfig lookup)
    {
        var names = (GameLibrary.LoadGame(game) as ReadableGame)?.Config.Lookup.Select(l => l.Name).ToList() ?? [];
        var name = lookup.Name;
        for (var n = 2; names.Any(taken => Names.Same(taken, name)); n++) name = $"{lookup.Name} {n}";
        YamlFile.Edit(Path.Combine(game, GameLibrary.GameFileName), p => p.Append(["lookup"], [new("name", name), new("url", lookup.Url)]));
    }

    /// <summary>The name the game knows a term's look-up site by: the shared site's address picks it.</summary>
    private string? SiteFor(Term term, Here here)
    {
        if (term.Site is not { } site) return null;
        var address = sharedConfig.Lookup.FirstOrDefault(l => Names.Same(l.Name, site))?.Url;
        return address is null ? site : here.Config.Lookup.FirstOrDefault(l => l.Url == address)?.Name ?? site;
    }

    // ---- lists ----

    /// <summary>A new list comes in whole; a list both have gains the entries, needs and links it lacks.</summary>
    private void AddList(string game, GoalListDefinition list, IdMap ids)
    {
        var text = WithCards(TextFile.Read(list.Path).Text, ids);
        var path = Path.Combine(ListFiles.SharedLists(game), list.File + ListFiles.Extension);
        if (!File.Exists(path))
        {
            WholeFile.Write(path, new System.Text.UTF8Encoding(false).GetBytes(text));
            return;
        }
        var theirs = ListFiles.LoadList(path, shared: true);
        if (!theirs.Readable)
        {
            Skipped.Add($"Left out {list.Name}: the game's own {list.File}{ListFiles.Extension} has a mistake in it to fix first.");
            return;
        }
        var source = GoalListFile.Over(new YamlPatcher(text));
        GoalListFile.Edit(theirs, file =>
        {
            foreach (var goal in list.Goals)
            {
                var mine = theirs.Goals.FirstOrDefault(g => Names.Same(g.Title, goal.Title));
                if (mine is null)
                {
                    file.PutGoal(source.TakeGoal(goal.Title));
                    continue;
                }
                foreach (var need in goal.Needs)
                {
                    if (!file.HasNeed(mine.Title, need.Name)) file.AddNeed(mine.Title, need with { Links = [] });
                    foreach (var link in need.Links) file.AddLink(mine.Title, need.Name, link);
                }
                foreach (var link in goal.Links) file.AddLink(mine.Title, null, link);
                if (mine.Card is null && goal.Card is { } card && ids.Find(card) is { } id) file.SetGoalValue(mine.Title, "card", id);
                if (mine.Lookup is null && goal.Lookup is { } lookup) file.SetGoalValue(mine.Title, "lookup", lookup);
            }
        });
    }

    /// <summary>The list's text with each entry's card pointing where it does in this game, or taken out when it's not coming along.</summary>
    private static string WithCards(string text, IdMap ids)
    {
        var patcher = new YamlPatcher(text);
        var count = patcher.Node(["entries"]) is { Kind: YamlNodeKind.Sequence } entries ? entries.Items.Count : 0;
        for (var at = 0; at < count; at++)
        {
            if (patcher.Node(["entries", at]) is not { Kind: YamlNodeKind.Mapping } entry || ListFiles.Filled(entry, "card") is not { } card) continue;
            if (ids.Find(card) is { } id) { if (id != card) patcher.Set(["entries", at, "card"], id); }
            else patcher.Remove(["entries", at, "card"]);
        }
        return patcher.Text;
    }

    // ---- reference ----

    private void AddReference(string game, Here here, ReferenceMatch match, IdMap ids, IReadOnlyCollection<ShareItem> chosen, DateOnly today)
    {
        var folder = Path.Combine(game, ReferenceFiles.FolderName);
        var from = Path.Combine(shared.Folder, ReferenceFiles.FolderName);
        foreach (var (item, at) in sharedReferences.Select((r, at) => (r, at)))
        {
            if (!chosen.Any(c => c.Kind == SharePartKind.Reference && c.Key == at.ToString()) || match.Find(item) is not null) continue;
            var adding = item with { Id = item.Id is null ? null : ids.Find(item.Id), Includes = item.Includes.Select(ids.Find).OfType<string>().ToList() };
            if (item is FileCard file)
            {
                var name = here.HasReferenceFile(file.File) ? FileNames.Unused(Path.GetFileNameWithoutExtension(file.File), Path.GetExtension(file.File), here.HasReferenceFile) : file.File;
                CopyFile(Path.Combine(from, file.File), Path.Combine(folder, name), file.IsMarkdown);
                here.AddReferenceFile(name);
                if (!file.IsListed) continue;
                adding = (FileCard)adding with { File = name };
            }
            if (item.Picture is { } picture && picture != ReferenceItem.NoPicture)
                adding = adding with { Picture = FileNames.IsSafe(picture) && File.Exists(Path.Combine(from, ReferenceFiles.PicturesFolder, picture))
                    ? CopyPicture(Path.Combine(from, ReferenceFiles.PicturesFolder), Path.Combine(folder, ReferenceFiles.PicturesFolder), picture)
                    : null };
            var entry = GameShare.SharedEntry(adding).Append(new("added", today.ToString("yyyy-MM-dd"))).ToList();
            YamlFile.Edit(Path.Combine(game, ReferenceFiles.IndexName), p => p.Append(["items"], entry));
        }
    }

    // ---- notes ----

    /// <summary>A note whose name the game uses for another text comes in as "name (shared)".</summary>
    private void AddNote(string game, string note)
    {
        var folder = Path.Combine(game, GameLibrary.NotesFolderName);
        var name = Path.GetFileName(note);
        if (File.Exists(Path.Combine(folder, name)))
        {
            var stem = $"{Path.GetFileNameWithoutExtension(name)} (shared)";
            name = FileNames.Unused(stem, NoteFiles.Extension, f => File.Exists(Path.Combine(folder, f)));
        }
        CopyFile(note, Path.Combine(folder, name), markdown: true);
    }

    // ---- files ----

    /// <summary>Copies a file. A Markdown text brings the pictures pasted into it, renamed where the name is taken by another picture.</summary>
    private static void CopyFile(string from, string to, bool markdown)
    {
        if (!markdown)
        {
            WholeFile.Write(to, ReferenceFiles.Read(from));
            return;
        }
        var (text, format) = TextFile.Read(from);
        var pictures = Path.Combine(Path.GetDirectoryName(from)!, PastedPictures.FolderName);
        var toPictures = Path.Combine(Path.GetDirectoryName(to)!, PastedPictures.FolderName);
        var renamed = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        foreach (var picture in PastedPictures.NamesIn(text))
        {
            if (!FileNames.IsSafe(picture) || !File.Exists(Path.Combine(pictures, picture))) continue;
            var name = CopyPicture(pictures, toPictures, picture);
            if (name != picture) renamed[picture] = name;
        }
        TextFile.Write(to, PastedPictures.Rename(text, renamed), format);
    }

    /// <summary>Copies a picture, unless the same one is there. Returns the name it has there.</summary>
    private static string CopyPicture(string from, string to, string name)
    {
        var data = ReferenceFiles.Read(Path.Combine(from, name));
        var there = Path.Combine(to, name);
        if (File.Exists(there) && ReferenceFiles.Read(there).SameAs(data)) return name;
        var free = Directory.Exists(to) ? PastedPictures.FreeName(to, name) : name;
        WholeFile.Write(Path.Combine(to, free), data);
        return free;
    }

    /// <summary>The game a shared file comes into, as it is now. Empty for a new game.</summary>
    private sealed class Here
    {
        private string? game;
        private HashSet<string> referenceFiles = new(StringComparer.OrdinalIgnoreCase);

        public GameConfig Config { get; private init; } = new();
        public IReadOnlyList<ReferenceItem> References { get; private init; } = [];
        public IReadOnlyList<GoalListDefinition> Lists { get; private init; } = [];
        public IReadOnlyList<Term> Terms { get; private init; } = [];

        public static Here Read(string? game)
        {
            if (game is null || !Directory.Exists(game)) return new Here();
            var references = new ReferenceFiles(game, NothingDeleted.Instance);
            var folder = references.Folder;
            return new Here
            {
                game = game,
                Config = (GameLibrary.LoadGame(game) as ReadableGame)?.Config ?? new GameConfig(),
                References = references.Load().Items,
                Lists = ListFiles.AllLists(game),
                Terms = new TermFile(game).Load().Terms,
                referenceFiles = Directory.Exists(folder) ? new HashSet<string>(Directory.EnumerateFiles(folder).Select(Path.GetFileName)!, StringComparer.OrdinalIgnoreCase) : new(StringComparer.OrdinalIgnoreCase),
            };
        }

        public string? ReferenceFolder => game is null ? null : Path.Combine(game, ReferenceFiles.FolderName);

        public bool HasReferenceFile(string name) => referenceFiles.Contains(name);

        public void AddReferenceFile(string name) => referenceFiles.Add(name);

        public bool HasPage(PageConfig page, ReferenceMatch match) => page.Url.Trim().Length > 0
            ? Config.Pages.Any(p => string.Equals(p.Url.Trim(), page.Url.Trim(), StringComparison.OrdinalIgnoreCase))
            : page.Card is { } card && match.FindHere(card) is { Id: { } id } && Config.Pages.Any(p => string.Equals(p.Card, id, StringComparison.OrdinalIgnoreCase));

        public bool HasLookup(LookupConfig lookup) => Config.Lookup.Any(l => l.Url == lookup.Url);

        public bool HasPicture(string name) => game is not null && GamePicture.Find(game, name) is not null;

        public bool HasTerm(Term term, string? site) => Terms.Any(t => Names.Same(t.Name, term.Name) && t.Url == term.Url && t.Site == site);

        /// <summary>The same note is there, under its name or as the "(shared)" copy an earlier share brought.</summary>
        public bool HasNote(string note)
        {
            if (game is null) return false;
            var folder = Path.Combine(game, GameLibrary.NotesFolderName);
            var text = TextFile.Read(note).Text;
            var stem = Path.GetFileNameWithoutExtension(note);
            return NoteFiles.List(folder).Any(n => (Same(NoteFiles.Title(n), stem) || NoteFiles.Title(n).StartsWith(stem + " (shared)", StringComparison.OrdinalIgnoreCase)) && TextFile.Read(n).Text == text);
        }

        /// <summary>Whether a shared list would add anything: an entry, a need, a link, or a card or look-up name an entry lacks.</summary>
        public bool WouldGain(GoalListDefinition list, ReferenceMatch match)
        {
            var mine = Lists.FirstOrDefault(l => l.Shared && Same(l.File, list.File));
            if (mine is null) return true;
            foreach (var goal in list.Goals)
            {
                var have = mine.Goals.FirstOrDefault(g => Names.Same(g.Title, goal.Title));
                if (have is null) return true;
                if (goal.Links.Any(l => !HasLink(have.Links, l))) return true;
                foreach (var need in goal.Needs)
                {
                    var haveNeed = have.Needs.FirstOrDefault(n => Names.Same(n.Name, need.Name));
                    if (haveNeed is null || need.Links.Any(l => !HasLink(haveNeed.Links, l))) return true;
                }
                if (have.Card is null && goal.Card is { } card && match.FindHere(card) is not null) return true;
                if (have.Lookup is null && goal.Lookup is not null) return true;
            }
            return false;
        }

        private static bool HasLink(IReadOnlyList<ListLink> links, ListLink link) => links.Any(l => l.Url == link.Url);

        private static bool Same(string a, string b) => string.Equals(a, b, StringComparison.OrdinalIgnoreCase);
    }

    /// <summary>Which of the game's reference items a shared one is: by id with the same place, else a page by address and title, a file by name and contents.</summary>
    private sealed class ReferenceMatch(IReadOnlyList<ReferenceItem> shared, Here here, string sharedFolder)
    {
        public ReferenceItem? Find(ReferenceItem item)
        {
            if (item.Id is { } id && here.References.FirstOrDefault(r => SameId(r.Id, id) && r.Location == item.Location) is { } byId) return byId;
            return item switch
            {
                WebPageCard page => here.References.OfType<WebPageCard>().FirstOrDefault(r => r.Url == page.Url && r.Title == page.Title),
                FileCard file => here.References.OfType<FileCard>().FirstOrDefault(r => string.Equals(r.File, file.File, StringComparison.OrdinalIgnoreCase) && SameFile(r, file)),
                _ => null,
            };
        }

        /// <summary>The game's item a shared id names, when that item is here already.</summary>
        public ReferenceItem? FindHere(string sharedId) => shared.FirstOrDefault(s => SameId(s.Id, sharedId)) is { } item ? Find(item) : null;

        private bool SameFile(FileCard mine, FileCard theirs) =>
            here.ReferenceFolder is { } folder && File.Exists(Path.Combine(folder, mine.File))
            && ReferenceFiles.Read(Path.Combine(folder, mine.File)).SameAs(ReferenceFiles.Read(Path.Combine(sharedFolder, ReferenceFiles.FolderName, theirs.File)));

        public static bool SameId(string? a, string? b) => a is not null && b is not null && string.Equals(a, b, StringComparison.OrdinalIgnoreCase);
    }

    /// <summary>
    /// Where each shared id points in the game: at the item that's here already, at a new item under its id or a free one,
    /// or nowhere when that item isn't coming along.
    /// </summary>
    private sealed class IdMap
    {
        private readonly ReferenceMatch match;
        private readonly ReferenceFiles references;
        private readonly Dictionary<string, string> made = new(StringComparer.OrdinalIgnoreCase);
        private readonly IReadOnlyList<ReferenceItem> adding;
        private readonly HashSet<string> taken = new(StringComparer.OrdinalIgnoreCase);   // ids here, mentioned here, or given out by this merge

        public IdMap(ReferenceMatch match, IReadOnlyList<ReferenceItem> chosen, Here here, ReferenceFiles references)
        {
            (this.match, this.references) = (match, references);
            adding = chosen.Where(c => match.Find(c) is null).ToList();
            foreach (var item in here.References)
            {
                if (item.Id is { } id) taken.Add(id);
                foreach (var included in item.Includes) taken.Add(included);
            }
            foreach (var goal in here.Lists.SelectMany(l => l.Goals)) if (goal.Card is { } card) taken.Add(card);
            foreach (var page in here.Config.Pages) if (page.Card is { } card) taken.Add(card);
            foreach (var item in adding)
            {
                if (item.Id is not { } id) continue;
                var free = taken.Contains(id) ? Slug.Unique(item.Name, taken.Contains, fallback: "card") : id;
                taken.Add(free);
                made[id] = free;
            }
        }

        /// <summary>The id in the game for a shared one; null when its item isn't here and isn't coming.</summary>
        public string? Find(string sharedId)
        {
            if (made.TryGetValue(sharedId, out var id)) return id;
            if (match.FindHere(sharedId) is not { } here) return null;
            var given = references.IdFor(here, taken.Contains);
            taken.Add(given);
            return made[sharedId] = given;
        }
    }
}
