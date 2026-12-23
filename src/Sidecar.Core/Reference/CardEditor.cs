using Sidecar.Core.Config;
using Sidecar.Core.IO;
using Sidecar.Core.Lists;
using Sidecar.Core.Lists.Goals;
using Sidecar.Core.Lists.Tracking;
using Sidecar.Core.Notes;

namespace Sidecar.Core.Reference;

/// <summary>Changes that reach both reference material and lists. Each returns what it did, to undo with ReferenceFiles.Undo.</summary>
public sealed class CardEditor(string game, string playthrough, IRecycleBin recycleBin, DateOnly today)
{
    private readonly ReferenceFiles files = new(game, recycleBin);
    private readonly ListEditor lists = new(game, playthrough, recycleBin, today);
    private readonly ProgressEditor progress = new(game, playthrough, today);

    private static bool IsSame(string? first, string? second) => string.Equals(first, second, StringComparison.OrdinalIgnoreCase);

    // ---- reading ----

    private Playthrough ReadPlaythrough() =>
        new(ListFiles.Lists(game, playthrough), ListFiles.LoadProgress(game, playthrough), files.Load().Items);

    /// <summary>Refuses a card that has a goal already.</summary>
    private void RefuseConnected(ReferenceItem card, string id)
    {
        if (ReadPlaythrough().FindCard(id)?.Goal is not { } there) return;
        throw new ArgumentException($"\"{card.Name}\" has a goal already, \"{there.Definition.Title}\" in {there.List.Definition.Name}.");
    }

    /// <summary>The card with this id as the index has it now.</summary>
    private ReferenceItem LoadCard(string id) =>
        files.Load().Items.FirstOrDefault(item => IsSame(item.Id, id)) ?? throw new GameChangedException();

    /// <summary>The card's id, giving it one when it has none.</summary>
    private string EnsureId(ReferenceItem card) => files.IdFor(card, IsMentioned);

    /// <summary>In a goal of any playthrough, or pinned to the sidebar. What other cards include is looked at there.</summary>
    private bool IsMentioned(string id)
    {
        foreach (var list in ListFiles.AllLists(game))
        {
            // A list that can't be read may mention any id.
            if (!list.Readable) return true;
            if (list.Goals.Any(goal => IsSame(goal.Card, id))) return true;
        }
        return LoadPages().Any(page => IsSame(page.Card, id));
    }

    private GoalListDefinition FindList(string file) =>
        ListFiles.Lists(game, playthrough).FirstOrDefault(list => IsSame(list.File, file)) ?? throw new GameChangedException();

    private static GoalDefinition FindGoalDefinition(GoalListDefinition list, string title) =>
        list.Goals.FirstOrDefault(goal => Names.Same(goal.Title, title)) ?? throw new GameChangedException();

    private void RequireReadable()
    {
        if (files.Load() is { Readable: false } index)
            throw new IOException($"{index.Problems[^1]} Fix that first; nothing was changed.");
        if (ListFiles.AllLists(game).FirstOrDefault(list => !list.Readable) is { } unreadable)
            throw new IOException($"{unreadable.Problems[0]} Fix that first; nothing was changed.");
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
            var id = EnsureId(card);
            RefuseConnected(card, id);
            listFile ??= lists.CreateList(newList ?? "", shared: true);
            title = lists.AddGoal(FindList(listFile), title, card: id, lookup: lookup);
            started = StartGoal(listFile, title);
        });
        return new CardStart(listFile!, title, started!, changes);
    }

    /// <summary>Starts a goal with what it includes that's in Later.</summary>
    public Started Start(string listFile, string title)
    {
        Started? started = null;
        var changes = GameFiles.Change(game, () => started = StartGoal(listFile, title));
        return started! with { Changes = changes };
    }

    private Started StartGoal(string listFile, string title)
    {
        var list = ReadPlaythrough().Lists.FirstOrDefault(each => IsSame(each.Definition.File, listFile)) ?? throw new GameChangedException();
        var goal = list.FindGoal(title) ?? throw new GameChangedException();
        return progress.Start([(list.Definition, goal.Definition.Title), .. ListLaterGoals(goal.GetAllIncludes())]);
    }

    /// <summary>The goals among these that are in Later.</summary>
    private static IEnumerable<(GoalListDefinition List, string Title)> ListLaterGoals(IEnumerable<Goal> goals) =>
        goals.Where(goal => goal.Place == GoalPlace.Later).Select(goal => (goal.List.Definition, goal.Definition.Title));

    /// <summary>
    /// Connects a goal that's there to a card. What the goal includes moves to the card where the other has a card too;
    /// so does its place in what includes it.
    /// </summary>
    public IReadOnlyList<FileChange> Connect(ReferenceItem card, GoalListDefinition list, string title) =>
        GameFiles.Change(game, () =>
        {
            RequireReadable();
            var id = EnsureId(card);
            RefuseConnected(card, id);
            var current = FindList(list.File);
            var goal = FindGoalDefinition(current, title);
            lists.SetCard(current, title, id);
            foreach (var other in current.Goals)
            {
                if (other.Card is not { } otherId) continue;
                if (!files.Load().Items.Any(item => IsSame(item.Id, otherId))) continue;
                if (goal.Includes.Any(included => Names.Same(included, other.Title)))
                    MoveInclude(goal.Title, other.Title, id, otherId);
                if (other.Includes.Any(included => Names.Same(included, goal.Title)))
                    MoveInclude(other.Title, goal.Title, otherId, id);
            }

            // Takes the include off the goals, and gives it to the cards when they can hold it.
            void MoveInclude(string biggerTitle, string smallerTitle, string biggerId, string smallerId)
            {
                lists.Exclude(current, biggerTitle, smallerTitle);
                var now = ReadPlaythrough();
                var bigger = now.FindCard(biggerId) ?? throw new GameChangedException();
                var smaller = now.FindCard(smallerId) ?? throw new GameChangedException();
                if (bigger.CanInclude(smaller)) AddInclude(biggerId, smallerId);
            }
        });

    /// <summary>Takes the connection between a goal and its card away. What they include stays with the card, and goes to the goal too.</summary>
    public IReadOnlyList<FileChange> Disconnect(GoalListDefinition list, string title) => GameFiles.Change(game, () =>
    {
        RequireReadable();
        if (FindGoalDefinition(FindList(list.File), title).Card is { } id) GiveBack(id, [FindList(list.File)]);
    });

    // ---- including ----

    private void AddInclude(string biggerId, string smallerId)
    {
        var card = LoadCard(biggerId);
        if (card.Includes.Any(included => IsSame(included, smallerId))) return;
        files.Set(card, card with { Includes = [.. card.Includes, smallerId] });
    }

    /// <summary>Makes one part of another. The cards hold it when both have one, else the goals do, which have to be in one list.</summary>
    public IReadOnlyList<FileChange> Include(GoalOrCard bigger, GoalOrCard smaller) => GameFiles.Change(game, () =>
    {
        RequireReadable();
        // Set when the cards hold it.
        string? biggerCardId = null, smallerCardId = null;
        if (bigger.Card is { } biggerCard && smaller.Card is { } smallerCard)
        {
            biggerCardId = EnsureId(biggerCard);
            smallerCardId = EnsureId(ReloadCard(smallerCard));
            RefuseIncluding(ReadPlaythrough(), biggerCardId, smallerCardId);
            AddInclude(biggerCardId, smallerCardId);
        }
        else if (bigger is GoalSide biggerGoalSide && smaller is GoalSide smallerGoalSide && IsSame(biggerGoalSide.List.File, smallerGoalSide.List.File))
        {
            RefuseIncluding(ReadPlaythrough(), null, null);
            lists.Include(biggerGoalSide.List, biggerGoalSide.Title, smallerGoalSide.Title);
        }
        else
        {
            throw new ArgumentException(
                $"\"{bigger.Name}\" can't include \"{smaller.Name}\": goals in different lists need a card in Reference each, and a card can only include other cards.");
        }

        // What's being worked on takes the new one along, with what that includes. Others that were put in Later stay there.
        var after = ReadPlaythrough();
        var biggerGoal = biggerCardId is not null ? after.FindCard(biggerCardId)?.Goal : FindGoal(after, bigger);
        var addedCard = smallerCardId is not null ? after.FindCard(smallerCardId) : null;
        var addedGoal = addedCard is not null ? addedCard.Goal : FindGoal(after, smaller);
        if (biggerGoal is not { Place: GoalPlace.Working }) return;
        if (addedGoal is { Place: GoalPlace.Working or GoalPlace.Finished }) return;
        // A card without a goal brings the goals of what it includes.
        var reached = addedGoal is not null
            ? addedGoal.GetAllIncludes().Prepend(addedGoal)
            : addedCard?.GetIncludedGoals() ?? [];
        var toStart = ListLaterGoals(reached).ToList();
        if (toStart.Count > 0) progress.Start(toStart);

        // Refuses including itself, or what includes it already.
        void RefuseIncluding(Playthrough current, string? biggerId, string? smallerId)
        {
            var biggerSide = FindGoalOrCard(current, bigger, biggerId);
            var smallerSide = FindGoalOrCard(current, smaller, smallerId);
            if (BuildSideKey(biggerSide) == BuildSideKey(smallerSide)) throw new ArgumentException($"\"{bigger.Name}\" can't include itself.");
            var fits = (biggerSide, smallerSide) switch
            {
                (Goal b, Goal s) => b.CanInclude(s),
                (Goal b, ReferenceCard s) => b.CanInclude(s),
                (ReferenceCard b, Goal s) => b.CanInclude(s),
                (ReferenceCard b, ReferenceCard s) => b.CanInclude(s),
                _ => true,
            };
            if (!fits)
                throw new ArgumentException($"\"{smaller.Name}\" includes \"{bigger.Name}\" already, so it can't be the other way around too.");
        }
    });

    /// <summary>The goal one side stands for in the files as they are now, or null when it's a card.</summary>
    private static Goal? FindGoal(Playthrough current, GoalOrCard side)
    {
        if (side is not GoalSide goal) return null;
        var now = current.Lists.FirstOrDefault(each => IsSame(each.Definition.File, goal.List.File));
        if (now is null) return null;
        return now.FindGoal(goal.Title) ?? throw new GameChangedException();
    }

    /// <summary>One side as a goal, or as a card when it has no list. Null for a card the files don't have.</summary>
    private static object? FindGoalOrCard(Playthrough current, GoalOrCard side, string? id) =>
        (object?)FindGoal(current, side) ?? current.FindCard(id);

    /// <summary>What tells two sides apart: a card connected to a goal is that goal.</summary>
    private static string? BuildSideKey(object? side) => side switch
    {
        Goal goal => $"goal {goal.Id.List}\n{goal.Id.Title}",
        ReferenceCard { Goal: { } goal } => $"goal {goal.Id.List}\n{goal.Id.Title}",
        ReferenceCard card => $"card {card.Id.ToLowerInvariant()}",
        _ => null,
    };

    /// <summary>A card as the index has it now: giving another one an id doesn't change it, but giving it one does.</summary>
    private ReferenceItem ReloadCard(ReferenceItem card) =>
        files.Load().Items.FirstOrDefault(item => item.IsSameEntry(AsIn(card, item))) ?? throw new GameChangedException();

    /// <summary>The card with the id, and for a file whether it's listed, that another one has.</summary>
    private static ReferenceItem AsIn(ReferenceItem card, ReferenceItem other) => (card, other) switch
    {
        (FileCard file, FileCard otherFile) => file with { Id = otherFile.Id, IsListed = otherFile.IsListed },
        _ => card with { Id = other.Id },
    };

    /// <summary>Takes one out of another: from the bigger card's includes, and from the bigger goal's, wherever it's there.</summary>
    public IReadOnlyList<FileChange> Exclude(GoalOrCard bigger, GoalOrCard smaller) => GameFiles.Change(game, () =>
    {
        if (bigger.Card?.Id is { } biggerId && smaller.Card?.Id is { } smallerId)
        {
            var card = LoadCard(biggerId);
            if (card.Includes.Any(included => IsSame(included, smallerId)))
                files.Set(card, card with { Includes = card.Includes.Where(included => !IsSame(included, smallerId)).ToList() });
        }
        if (bigger is GoalSide { List: var list, Title: var title } && smaller is GoalSide { Title: var smallerTitle })
        {
            var goal = list.Goals.FirstOrDefault(each => Names.Same(each.Title, title));
            if (goal is not null && goal.Includes.Any(included => Names.Same(included, smallerTitle)))
                lists.Exclude(list, title, smallerTitle);
        }
    });

    // ---- changing, deleting, and the sidebar ----

    /// <summary>Changes a card. A new address goes for its place in the sidebar too, and for a link to the same page that its goals have.</summary>
    public IReadOnlyList<FileChange> Update(ReferenceItem card,
        string title,
        string? group,
        string? source,
        string? url,
        IReadOnlyList<string>? tags = null) => GameFiles.Change(game, () =>
    {
        files.Update(card, title, group, source, url, tags);
        // Only a web page card with an id has an address that others follow.
        if (card is not WebPageCard { Id: { } id, Url: var old }) return;
        var now = url?.Trim();
        if (now is null || now == old) return;
        var pages = LoadPages();
        for (var i = 0; i < pages.Count; i++)
        {
            if (!IsSame(pages[i].Card, id) || pages[i].Url != old) continue;
            Sidebar.UpdatePage(Folder, i, pages[i], new PageConfig { Title = pages[i].Title, Url = now, Card = pages[i].Card });
        }
        foreach (var list in ListFiles.AllLists(game))
        {
            if (!list.Readable) continue;
            foreach (var goal in list.Goals)
            {
                if (!IsSame(goal.Card, id)) continue;
                if (goal.Links.Any(link => link.Url == now)) continue;
                if (goal.Links.FirstOrDefault(link => link.Url == old) is { } oldLink)
                    lists.UpdateLink(list, goal.Title, null, oldLink, oldLink with { Url = now });
            }
        }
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
                RemovePins(id);
            }

            deleted = files.Delete(card);
        });
        // Its own files too, which aren't among the ones that Change looks at.
        return [.. changes, .. deleted.Where(file => !changes.Any(change => IsSame(change.Path, file.Path)))];
    }

    /// <summary>Disconnects goals from a card. Between goals in one list, what the cards held goes to the goals.</summary>
    private void GiveBack(string id, IReadOnlyList<GoalListDefinition> among)
    {
        var cards = files.Load().Items;

        IReadOnlyList<string> ListCardIncludes(string? cardId) =>
            cardId is null ? [] : cards.FirstOrDefault(card => IsSame(card.Id, cardId))?.Includes ?? [];

        foreach (var list in among)
        {
            foreach (var goal in list.Goals)
            {
                if (!IsSame(goal.Card, id)) continue;
                foreach (var includedId in ListCardIncludes(id))
                {
                    foreach (var smaller in list.Goals)
                    {
                        if (IsSame(smaller.Card, includedId)) lists.Include(list, goal.Title, smaller.Title);
                    }
                }
                foreach (var bigger in list.Goals)
                {
                    if (ListCardIncludes(bigger.Card).Any(included => IsSame(included, id))) lists.Include(list, bigger.Title, goal.Title);
                }
                lists.SetCard(list, goal.Title, null);
            }
        }
    }

    private GameEditor Sidebar => new(Path.GetDirectoryName(Path.GetDirectoryName(game)!)!, recycleBin);
    private string Folder => Path.GetFileName(game);

    /// <summary>Puts a card among the pages in the sidebar.</summary>
    public IReadOnlyList<FileChange> Pin(ReferenceItem card) => GameFiles.Change(game, () =>
    {
        if (card.Id is null) RequireReadable(); // a list that can't be read may mention any id
        var id = EnsureId(card);
        if (LoadPages().Any(page => IsSame(page.Card, id))) return;
        // A card for a file has no address; the sidebar opens it through the card.
        var url = card is WebPageCard page ? page.Url : "";
        Sidebar.AddPage(Folder, new PageConfig { Title = card.Name, Url = url, Card = id });
    });

    public IReadOnlyList<FileChange> Unpin(ReferenceItem card) => GameFiles.Change(game, () =>
    {
        if (card.Id is { } id) RemovePins(id);
    });

    /// <summary>Takes every sidebar page for the card away.</summary>
    /// <summary>The game's pages as game.yaml has them now: none when it can't be read.</summary>
    private List<PageConfig> LoadPages() => GameLibrary.LoadGame(game) is ReadableGame read ? read.Config.Pages : [];

    private void RemovePins(string id)
    {
        var pages = LoadPages();
        for (var i = pages.Count - 1; i >= 0; i--)
        {
            if (IsSame(pages[i].Card, id)) Sidebar.RemovePage(Folder, i, pages[i]);
        }
    }

    /// <summary>Makes a page that's only in the sidebar a card instead.</summary>
    public IReadOnlyList<FileChange> MoveToReference(PageConfig page) => GameFiles.Change(game, () =>
    {
        var pages = LoadPages();
        var at = pages.FindIndex(each => each.Title == page.Title && each.Url == page.Url && each.Card == page.Card);
        if (at < 0) throw new GameChangedException();
        var title = string.IsNullOrWhiteSpace(page.Title) ? new Uri(page.Url).Host : page.Title;
        files.AddPage(title, null, page.Url, today);
        Sidebar.RemovePage(Folder, at, page);
    });
}
