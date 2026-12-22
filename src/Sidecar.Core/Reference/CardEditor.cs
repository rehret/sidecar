using Sidecar.Core.Config;
using Sidecar.Core.IO;
using Sidecar.Core.Lists;
using Sidecar.Core.Notes;

namespace Sidecar.Core.Reference;

/// <summary>Changes that reach both reference material and lists. Each returns what it did, to undo with ReferenceFiles.Undo.</summary>
public sealed class CardEditor(string game, string playthrough, IRecycleBin recycleBin, DateOnly today)
{
    private readonly ReferenceFiles files = new(game, recycleBin);
    private readonly ListEditor lists = new(game, playthrough, recycleBin, today);

    private static bool Same(string? a, string? b) => string.Equals(a, b, StringComparison.OrdinalIgnoreCase);

    // ---- reading ----

    /// <summary>The ids of the cards, with what each includes, as a Tracker takes them.</summary>
    public static IReadOnlyDictionary<string, IReadOnlyList<string>> Includes(IEnumerable<ReferenceItem> items) =>
        items.Where(i => i.Id is not null).DistinctBy(i => i.Id, StringComparer.OrdinalIgnoreCase).ToDictionary(i => i.Id!, i => i.Includes, StringComparer.OrdinalIgnoreCase);

    private Tracker Read() => new(ListFiles.Lists(game, playthrough), ListFiles.LoadProgress(game, playthrough), Includes(files.Load().Items));

    private ReferenceItem CardOf(string id) => files.Load().Items.FirstOrDefault(i => Same(i.Id, id)) ?? throw new GameChangedException();

    private string IdOf(ReferenceItem card) => files.IdFor(card, Mentioned);

    /// <summary>In a goal of any playthrough, or pinned to the sidebar. What other cards include is looked at there.</summary>
    private bool Mentioned(string id) => ListFiles.AllLists(game).Any(l => !l.Readable || l.Entries.Any(e => Same(e.Card, id)))
        || GameLibrary.LoadGame(game).Config?.Pages.Any(p => Same(p.Card, id)) == true;

    private GoalListDefinition ListAt(string file) => ListFiles.Lists(game, playthrough).FirstOrDefault(l => Same(l.File, file)) ?? throw new GameChangedException();

    private static GoalDefinition EntryIn(GoalListDefinition list, string title) => list.Entries.FirstOrDefault(e => Names.Same(e.Title, title)) ?? throw new GameChangedException();

    private void RequireReadable()
    {
        if (files.Load() is { Readable: false } index) throw new IOException($"{index.Problems[^1]} Fix that first; nothing was changed.");
        if (ListFiles.AllLists(game).FirstOrDefault(l => !l.Readable) is { } list) throw new IOException($"{list.Problems[0]} Fix that first; nothing was changed.");
    }

    // ---- starting ----

    /// <summary>Makes a goal for a card and starts it.</summary>
    /// <param name="listFile">The list it goes in, or null for a new one.</param>
    /// <param name="newList">What the new list is called.</param>
    public CardStart Start(ReferenceItem card, string title, string? lookup, string? listFile, string? newList)
    {
        Started? started = null;
        var changes = GameFiles.Change(game, () =>
        {
            RequireReadable();
            var id = IdOf(card);
            if (Read().Includes.FindGoalOfCard(id) is { } there) throw new ArgumentException($"\"{card.Name}\" has a goal already, \"{there.Entry.Title}\" in {there.List.Name}.");
            listFile ??= lists.CreateList(newList ?? "", shared: true);
            title = lists.AddEntry(ListAt(listFile), title, card: id, lookup: lookup);
            started = StartIn(listFile, title);
        });
        return new CardStart(listFile!, title, started!, changes);
    }

    /// <summary>
    /// Starts a goal with what it includes that's in Later.
    /// </summary>
    public Started Start(string listFile, string title)
    {
        Started? started = null;
        var changes = GameFiles.Change(game, () => started = StartIn(listFile, title));
        return started! with { Changes = changes };
    }

    private Started StartIn(string listFile, string title)
    {
        var track = Read();
        var list = track.Lists.FirstOrDefault(l => Same(l.File, listFile)) ?? throw new GameChangedException();
        var entry = EntryIn(list, title);
        return lists.Start([(list, entry.Title), .. ToStart(track, track.Includes.GetAllIncludes(track.Includes.GetNode(list, entry)))]);
    }

    private static IEnumerable<(GoalListDefinition List, string Title)> ToStart(Tracker track, IEnumerable<GoalNode> included) =>
        included.Where(n => n.Entry is not null && track.Status.GetPlace(n.List!, n.Entry) == GoalPlace.Later).Select(n => (n.List!, n.Entry!.Title));

    /// <summary>
    /// Connects a goal that's there to a card. What the goal includes moves to the card where the other has a card too;
    /// so does its place in what includes it.
    /// </summary>
    public IReadOnlyList<FileChange> Connect(ReferenceItem card, GoalListDefinition list, string title) => GameFiles.Change(game, () =>
    {
        RequireReadable();
        var id = IdOf(card);
        if (Read().Includes.FindGoalOfCard(id) is { } there) throw new ArgumentException($"\"{card.Name}\" has a goal already, \"{there.Entry.Title}\" in {there.List.Name}.");
        var now = ListAt(list.File);
        var entry = EntryIn(now, title);
        lists.SetCard(now, title, id);
        foreach (var other in now.Entries.Where(e => e.Card is not null && files.Load().Items.Any(i => Same(i.Id, e.Card))))
        {
            if (entry.Includes.Any(t => Names.Same(t, other.Title))) Move(entry.Title, other.Title, id, other.Card!);
            if (other.Includes.Any(t => Names.Same(t, entry.Title))) Move(other.Title, entry.Title, other.Card!, id);
        }

        void Move(string bigger, string smaller, string biggerId, string smallerId)
        {
            lists.Exclude(now, bigger, smaller);
            var track = Read();
            if (track.Includes.CanInclude(track.Includes.GetCardNode(biggerId), track.Includes.GetCardNode(smallerId))) AddInclude(biggerId, smallerId);
        }
    });

    /// <summary>Takes the connection between a goal and its card away. What they include stays with the card, and goes to the goal too.</summary>
    public IReadOnlyList<FileChange> Disconnect(GoalListDefinition list, string title) => GameFiles.Change(game, () =>
    {
        RequireReadable();
        if (EntryIn(ListAt(list.File), title).Card is { } id) GiveBack(id, [ListAt(list.File)]);
    });

    // ---- including ----

    private void AddInclude(string bigger, string smaller)
    {
        var card = CardOf(bigger);
        if (!card.Includes.Any(i => Same(i, smaller))) files.Set(card, card with { Includes = [.. card.Includes, smaller] });
    }

    /// <summary>Makes one part of another. The cards hold it when both have one, else the goals do, which have to be in one list.</summary>
    public IReadOnlyList<FileChange> Include(GoalOrCard bigger, GoalOrCard smaller) => GameFiles.Change(game, () =>
    {
        RequireReadable();
        GoalNode Node(Tracker track, GoalOrCard of, string? id) => of.List is { } list && track.Lists.FirstOrDefault(l => Same(l.File, list.File)) is { } now ? track.Includes.GetNode(now, EntryIn(now, of.Title!)) : track.Includes.GetCardNode(id!);
        string? held = null, took = null;
        if (bigger.Card is not null && smaller.Card is not null)
        {
            var (big, small) = (IdOf(bigger.Card), IdOf(Again(smaller.Card)));
            var track = Read();
            Refuse(track, Node(track, bigger, big), Node(track, smaller, small));
            AddInclude(held = big, took = small);
        }
        else if (bigger.List is { } list && smaller.List is { } other && Same(list.File, other.File))
        {
            var track = Read();
            Refuse(track, Node(track, bigger, null), Node(track, smaller, null));
            lists.Include(list, bigger.Title!, smaller.Title!);
        }
        else throw new ArgumentException($"\"{bigger.Name}\" can't include \"{smaller.Name}\": goals in different lists need a card in Reference each, and a card can only include other cards.");

        // What's being worked on takes the new one along, with what that includes. Others that were put in Later stay there.
        var after = Read();
        var node = held is not null ? after.Includes.GetCardNode(held) : Node(after, bigger, null);
        var added = took is not null ? after.Includes.GetCardNode(took) : Node(after, smaller, null);
        if (node.Entry is null || after.Status.GetPlace(node.List!, node.Entry) != GoalPlace.Working || added.Entry is not null && after.Status.GetPlace(added.List!, added.Entry) is GoalPlace.Working or GoalPlace.Finished) return;
        if (ToStart(after, after.Includes.GetAllIncludes(added).Prepend(added)).ToList() is { Count: > 0 } goals) lists.Start(goals);

        void Refuse(Tracker track, GoalNode big, GoalNode small)
        {
            if (big == small) throw new ArgumentException($"\"{bigger.Name}\" can't include itself.");
            if (!track.Includes.CanInclude(big, small)) throw new ArgumentException($"\"{smaller.Name}\" includes \"{bigger.Name}\" already, so it can't be the other way around too.");
        }
    });

    /// <summary>A card as the index has it now: giving another one an id doesn't change it, but giving it one does.</summary>
    private ReferenceItem Again(ReferenceItem card) =>
        files.Load().Items.FirstOrDefault(i => i.IsSameEntry(card with { Id = i.Id, IsListed = i.IsListed })) ?? throw new GameChangedException();

    public IReadOnlyList<FileChange> Exclude(GoalNode bigger, GoalNode smaller) => GameFiles.Change(game, () =>
    {
        if (bigger.Card is { } id && smaller.Card is { } other && CardOf(id) is var card && card.Includes.Any(i => Same(i, other)))
            files.Set(card, card with { Includes = card.Includes.Where(i => !Same(i, other)).ToList() });
        if (bigger.Entry is { } entry && smaller.Entry is { } part && entry.Includes.Any(t => Names.Same(t, part.Title))) lists.Exclude(bigger.List!, entry.Title, part.Title);
    });

    // ---- changing, deleting, and the sidebar ----

    /// <summary>Changes a card. A new address goes for its place in the sidebar too, and for a link to the same page that its goals have.</summary>
    public IReadOnlyList<FileChange> Update(ReferenceItem card, string title, string? group, string? source, string? url, IReadOnlyList<string>? tags = null) => GameFiles.Change(game, () =>
    {
        files.Update(card, title, group, source, url, tags);
        if (card is not { Id: { } id, File: null, Url: { } old } || url?.Trim() is not { } now || now == old) return;
        var pages = GameLibrary.LoadGame(game).Config?.Pages ?? [];
        for (var i = 0; i < pages.Count; i++)
            if (Same(pages[i].Card, id) && pages[i].Url == old) Sidebar.UpdatePage(Folder, i, pages[i], new PageConfig { Title = pages[i].Title, Url = now, Card = pages[i].Card });
        foreach (var list in ListFiles.AllLists(game).Where(l => l.Readable))
            foreach (var entry in list.Entries.Where(e => Same(e.Card, id) && !e.Links.Any(l => l.Url == now)))
                if (entry.Links.FirstOrDefault(l => l.Url == old) is { } link) lists.UpdateLink(list, entry.Title, null, link, link with { Url = now });
    });

    /// <summary>Deletes a card. Its goals stay, with what the card included, and its place in the sidebar goes.</summary>
    public IReadOnlyList<FileChange> Delete(ReferenceItem card)
    {
        IReadOnlyList<FileChange> deleted = [];
        var changes = GameFiles.Change(game, () =>
        {
            if (card.Id is { } id)
            {
                RequireReadable();
                GiveBack(id, ListFiles.AllLists(game));
                Unpin(id);
            }
            deleted = files.Delete(card);
        });
        // Its own files too, which aren't among the ones that Change looks at.
        return [.. changes, .. deleted.Where(d => !changes.Any(c => Same(c.Path, d.Path)))];
    }

    /// <summary>Disconnects goals from a card. Between goals in one list, what the cards held goes to the goals.</summary>
    private void GiveBack(string id, IReadOnlyList<GoalListDefinition> among)
    {
        var cards = Includes(files.Load().Items);
        IReadOnlyList<string> Of(string? card) => card is not null && cards.TryGetValue(card, out var ids) ? ids : [];
        foreach (var list in among)
            foreach (var entry in list.Entries.Where(e => Same(e.Card, id)))
            {
                foreach (var smaller in Of(id).SelectMany(i => list.Entries.Where(e => Same(e.Card, i)))) lists.Include(list, entry.Title, smaller.Title);
                foreach (var bigger in list.Entries.Where(e => Of(e.Card).Any(i => Same(i, id)))) lists.Include(list, bigger.Title, entry.Title);
                lists.SetCard(list, entry.Title, null);
            }
    }

    private GameEditor Sidebar => new(Path.GetDirectoryName(Path.GetDirectoryName(game)!)!, recycleBin);
    private string Folder => Path.GetFileName(game);

    /// <summary>Puts a card among the pages in the sidebar.</summary>
    public IReadOnlyList<FileChange> Pin(ReferenceItem card) => GameFiles.Change(game, () =>
    {
        if (card.Id is null) RequireReadable();   // a list that can't be read may mention any id
        var id = IdOf(card);
        if (GameLibrary.LoadGame(game).Config?.Pages.Any(p => Same(p.Card, id)) == true) return;
        Sidebar.AddPage(Folder, new PageConfig { Title = card.Name, Url = card.File is null ? card.Url! : "", Card = id });
    });

    public IReadOnlyList<FileChange> Unpin(ReferenceItem card) => GameFiles.Change(game, () => { if (card.Id is { } id) Unpin(id); });

    private void Unpin(string id)
    {
        var pages = GameLibrary.LoadGame(game).Config?.Pages ?? [];
        for (var i = pages.Count - 1; i >= 0; i--) if (Same(pages[i].Card, id)) Sidebar.RemovePage(Folder, i, pages[i]);
    }

    /// <summary>Makes a page that's only in the sidebar a card instead.</summary>
    public IReadOnlyList<FileChange> MoveToReference(PageConfig page) => GameFiles.Change(game, () =>
    {
        var at = GameLibrary.LoadGame(game).Config?.Pages.FindIndex(p => p.Title == page.Title && p.Url == page.Url && p.Card == page.Card) ?? -1;
        if (at < 0) throw new GameChangedException();
        files.AddPage(string.IsNullOrWhiteSpace(page.Title) ? new Uri(page.Url).Host : page.Title, null, page.Url, today);
        Sidebar.RemovePage(Folder, at, page);
    });
}
