using System.Globalization;
using Sidecar.Core.Config;
using Sidecar.Core.IO;
using Sidecar.Core.Journals;
using Sidecar.Core.Lists;
using Sidecar.Core.Lists.Lookups;
using Sidecar.Core.Notes;
using Sidecar.Core.Reference;

namespace Sidecar.Core.Search;

/// <summary>Everything in the games that can be found, read once. What can't be read is left out: its own screen says what's wrong with it.</summary>
public sealed class SearchIndex(IReadOnlyList<SearchItem> items)
{
    private const int MostPerFile = 6, LongestLine = 300;
    private const long LargestFile = 5_000_000;
    private const CompareOptions Loosely = CompareOptions.IgnoreCase | CompareOptions.IgnoreNonSpace;

    public static SearchIndex Of(IEnumerable<SearchGame> games) => new(games.SelectMany(ItemsIn).ToList());

    /// <summary>
    /// What holds every typed word, in any order, the closest match first. No words find nothing.
    /// Accents don't have to be typed.
    /// </summary>
    public IReadOnlyList<SearchItem> Find(string query, Func<SearchItem, bool> among, int most)
    {
        var words = WordsIn(query);
        if (words.Count == 0) return [];
        return items.Where(among).Select((item, at) => (item, at, rank: Rank(item, words))).Where(f => f.rank is not null)
            .OrderBy(f => f.rank).ThenBy(f => f.item.Kind).ThenBy(f => f.item.Text.Length > LongestLine ? LongestLine : f.item.Text.Length).ThenBy(f => f.at)
            .GroupBy(f => f.item.IsWhole ? (object)f.at : (f.item.Game, f.item.Kind, f.item.File, f.item.Entry)).SelectMany(g => g.Take(MostPerFile))
            .OrderBy(f => f.rank).ThenBy(f => f.item.Kind).Take(most).Select(f => f.item).ToList();
    }

    public static IReadOnlyList<string> WordsIn(string query) => query.Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries);

    public static int PlaceOf(string word, string text, int from = 0) => CultureInfo.CurrentCulture.CompareInfo.IndexOf(text, word, from, Loosely);

    /// <summary>Null when it doesn't match.</summary>
    private static int? Rank(SearchItem item, IReadOnlyList<string> words)
    {
        var inText = words.Where(w => PlaceOf(w, item.Text) >= 0).ToList();
        // Its group or site alone is enough for an item, but a list's name shouldn't bring up everything in it.
        if (inText.Count == 0 && (!item.IsWhole || item.Kind is SearchKind.Entry or SearchKind.Need)) return null;
        if (words.Except(inText).Any(w => PlaceOf(w, item.Context) < 0)) return null;
        if (!item.IsWhole && words.All(w => PlaceOf(w, item.Context) >= 0)) return null;
        var rank = inText.Count == 0 ? 5 : inText.Count < words.Count ? 4 : PlaceOf(string.Join(' ', words), item.Text) == 0 ? 0 : words.All(w => StartsAWord(w, item.Text)) ? 1 : 2;
        return item.IsWhole ? rank : rank + 1;
    }

    private static bool StartsAWord(string word, string text)
    {
        for (var at = PlaceOf(word, text); at >= 0; at = at + 1 < text.Length ? PlaceOf(word, text, at + 1) : -1)
            if (at == 0 || !char.IsLetterOrDigit(text[at - 1])) return true;
        return false;
    }

    // ---- reading ----

    private static IEnumerable<SearchItem> ItemsIn(SearchGame searched)
    {
        var game = searched.Game;
        if (game.Config is null) return [];
        return Kept(() => ReferenceItems(game)).Concat(Kept(() => Notes(game))).Concat(Kept(() => Lists(searched))).Concat(Kept(() => Pages(game))).Concat(Kept(() => Journal(searched)));
    }

    private static IEnumerable<SearchItem> Kept(Func<IEnumerable<SearchItem>> read)
    {
        try { return read().ToList(); }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException) { return []; }
    }

    private static IEnumerable<SearchItem> ReferenceItems(GameEntry game)
    {
        var files = new ReferenceFiles(game.FolderPath, new WindowsRecycleBin());
        foreach (var item in files.Load().Items)
        {
            var kind = item.Kind switch
            {
                ReferenceKind.Picture => SearchKind.Picture,
                ReferenceKind.Page => SearchKind.WebPage,
                ReferenceKind.Table => SearchKind.Table,
                ReferenceKind.Text => SearchKind.Text,
                _ => SearchKind.File,
            };
            var groups = string.Join(", ", item.Groups);
            var tags = string.Join(", ", item.Tags);
            var page = item as WebPageCard;
            var file = item as FileCard;
            var site = page is null ? "" : LinkLabel.Short(page.Url, "");
            var whole = new SearchItem(game.FolderName, kind, item.Name, $"{groups} {tags} {site}", string.Join(" · ", new[] { groups, tags, site }.Where(s => s.Length > 0))) { File = file?.File, Url = page?.Url };
            yield return whole;
            foreach (var line in Lines(whole, $"{item.Notes}\n{page?.Text}")) yield return line with { At = null };
            if (file is not { IsMissing: false } || kind is not (SearchKind.Table or SearchKind.Text)) continue;
            foreach (var part in Kept(() => Parts(whole, files.PathOf(file.File)))) yield return part;
        }
    }

    private static IEnumerable<SearchItem> Parts(SearchItem whole, string path)
    {
        if (new FileInfo(path).Length > LargestFile) return [];
        var data = ReferenceFiles.Read(path);
        return whole.Kind == SearchKind.Table
            ? CsvTable.Parse(data).Rows.Select((row, i) => whole with { Text = string.Join("   ", row.Where(c => c.Length > 0)), Context = whole.Text, Where = $"A row in {whole.Text}", At = i, IsWhole = false })
            : Lines(whole, TextFile.Decode(data).Text);
    }

    private static IEnumerable<SearchItem> Lines(SearchItem whole, string text) =>
        text.Split('\n').Select((line, i) => whole with { Text = line.Trim(), Context = whole.Text, Where = $"In {whole.Text}", At = i, IsWhole = false }).Where(l => l.Text.Length > 0);

    private static IEnumerable<SearchItem> Notes(GameEntry game)
    {
        foreach (var path in NoteFiles.List(game.NotesPath))
        {
            var whole = new SearchItem(game.FolderName, SearchKind.Note, NoteFiles.Title(path), "", "") { File = path };
            yield return whole;
            foreach (var line in Kept(() => new FileInfo(path).Length > LargestFile ? [] : Lines(whole, TextFile.Decode(ReferenceFiles.Read(path)).Text))) yield return line;
        }
    }

    private static IEnumerable<SearchItem> Lists(SearchGame searched)
    {
        foreach (var list in ListFiles.Lists(searched.Game.FolderPath, searched.Playthrough))
        {
            var whole = new SearchItem(searched.Game.FolderName, SearchKind.List, list.Name, "", "") { File = list.File };
            yield return whole;
            foreach (var entry in list.Goals)
            {
                var found = whole with { Kind = SearchKind.Entry, Text = entry.Title, Context = list.Name, Where = $"In {list.Name}", Entry = entry.Title };
                yield return found;
                foreach (var line in Lines(found, entry.Notes)) yield return line with { At = null };
                foreach (var need in entry.Needs) yield return found with { Kind = SearchKind.Need, Text = need.Name, Context = $"{entry.Title} {list.Name}", Where = $"Needed for {entry.Title}, in {list.Name}" };
            }
        }
    }

    private static IEnumerable<SearchItem> Pages(GameEntry game)
    {
        foreach (var page in game.Config!.Pages.Where(p => GameLibrary.IsWebUrl(p.Url) && p.Card is null))
        {
            var site = LinkLabel.Short(page.Url, "");
            yield return new SearchItem(game.FolderName, SearchKind.Page, string.IsNullOrWhiteSpace(page.Title) ? site : page.Title, site, site) { Url = page.Url };
        }
    }

    private static IEnumerable<SearchItem> Journal(SearchGame searched) =>
        new JournalFile(searched.Game.FolderPath, searched.Playthrough).Load().Entries.SelectMany((entry, i) => $"{entry.Happened}\n{entry.Next}".Split('\n')
            .Where(l => l.Trim().Length > 0).Select(l => new SearchItem(searched.Game.FolderName, SearchKind.Journal, l.Trim(), entry.DateText, entry.DateText) { At = i, IsWhole = false }));
}
