using Sidecar.Core.Lists;
using Sidecar.Core.Reference;

namespace Sidecar.Core.Tests.Lists;

/// <summary>
/// Temporary, while callers move from Tracker to Playthrough: both give the same answer to every question, over
/// generated playthroughs with includes, loops, cards, every place, and every kind of requirement. Deleted with Tracker.
/// </summary>
public sealed class PlaythroughAgreementTests
{
    private static readonly string[] Items = ["Steel", "Pilot", "Paint", "Blueprint"];
    private static readonly string[] Titles = ["Scout", "Hauler", "Fleet", "Dock", "Yard"];
    private static readonly string[] CardIds = ["c1", "c2", "c3", "c4"];

    [Fact]
    public void Playthrough_and_tracker_agree_on_generated_playthroughs()
    {
        for (var seed = 0; seed < 3000; seed++) Compare(seed);
    }

    private static void Compare(int seed)
    {
        var random = new Random(seed);
        var (lists, progress, cards) = Generate(random);
        var track = new Tracker(lists, progress, CardEditor.Includes(cards));
        var playthrough = new Playthrough(lists, progress, cards);

        void Same<T>(T expected, T actual, string what)
        {
            if (!EqualityComparer<T>.Default.Equals(expected, actual))
                Assert.Fail($"seed {seed}: {what}: Tracker says {expected}, Playthrough says {actual}");
        }

        string Ids(IEnumerable<GoalId> ids) => string.Join(", ", ids.Select(id => $"{id.List}/{id.Title}"));

        string NodeIds(IEnumerable<GoalNode> nodes) => Ids(nodes.Where(n => n.Entry is not null)
            .Select(n => new GoalId(n.List!.File, n.Entry!.Title)));

        string GoalIds(IEnumerable<Goal> goals) => Ids(goals.Select(g => g.Id));

        string OldIds(IEnumerable<(GoalListDefinition List, GoalDefinition Entry)> goals) =>
            Ids(goals.Select(g => new GoalId(g.List.File, g.Entry.Title)));

        Same(OldIds(track.Status.GetActiveGoals()), GoalIds(playthrough.ActiveGoals), "active goals");
        Same(OldIds(track.Status.GetFinishedGoals()), GoalIds(playthrough.FinishedGoals), "finished goals");
        Same(OldIds(track.Status.GetUnfinishedGoals()), GoalIds(playthrough.UnfinishedGoals), "unfinished goals");
        Same(Describe(track.Requirements.GetShortfalls()), Describe(playthrough.GetShortfalls()), "shortfalls");
        Same(Describe(track.Requirements.GetOptionalShortfalls()), Describe(playthrough.GetOptionalShortfalls()),
            "optional shortfalls");
        foreach (var item in Items.Append("Nothing"))
            Same(track.Requirements.IsConsumed(item), playthrough.IsConsumed(item), $"consumed {item}");

        foreach (var goal in playthrough.Goals)
        {
            var list = goal.List.Definition;
            var entry = goal.Definition;
            var node = track.Includes.GetNode(list, entry);
            var name = $"{goal.Id.List}/{goal.Id.Title}";
            Same(track.Status.FindProgress(list, entry), goal.Progress, $"{name} progress");
            Same(track.Status.GetPlace(list, entry), goal.Place, $"{name} place");
            Same(string.Join("; ", track.Requirements.GetGoalRequirements(entry)), string.Join("; ", goal.Requirements),
                $"{name} requirements");
            Same(string.Join("; ", track.Requirements.GetRequired(entry)), string.Join("; ", goal.RequiredItems),
                $"{name} required");
            Same(NodeIds(track.Requirements.FindBlockingGoals(entry)), GoalIds(goal.FindBlockingGoals()),
                $"{name} blocking");
            Same(track.Requirements.CanFinish(entry), goal.CanFinish(), $"{name} can finish");
            Same(track.Requirements.IsReady(entry), goal.IsReady(), $"{name} ready");
            Same(track.Requirements.GetCompletion(entry), goal.GetCompletion(), $"{name} completion");
            Same(string.Join("; ", track.Requirements.GetTotals(node)), string.Join("; ", goal.GetTotals()),
                $"{name} totals");
            Same(Describe(track.Requirements.GetShortfalls(goal.Id)), Describe(goal.GetShortfalls()),
                $"{name} shortfalls");
            Same(Describe(track.Requirements.GetOptionalShortfalls(goal.Id)), Describe(goal.GetOptionalShortfalls()),
                $"{name} optional shortfalls");
            foreach (var requirement in goal.Requirements)
            {
                Same(track.Requirements.IsMet(list, entry, requirement), goal.IsMet(requirement),
                    $"{name} met {requirement.Item.Key}");
                Same(Describe(track.Requirements.FindRemainingOptional(list, entry, requirement.Item)),
                    Describe(goal.FindRemainingOptional(requirement.Item)), $"{name} remaining {requirement.Item.Key}");
            }

            Same(NodeIds(track.Includes.GetDirectIncludes(node)), GoalIds(goal.Includes), $"{name} includes");
            Same(NodeIds(track.Includes.GetAllIncludes(node)), GoalIds(goal.GetAllIncludes()), $"{name} all includes");
            Same(NodeIds(track.Includes.GetCountedIncludes(node)), GoalIds(goal.GetCountedIncludes()),
                $"{name} counted includes");
            Same(NodeIds(track.Includes.GetIncludedBy(node)), GoalIds(goal.IncludedBy), $"{name} included by");
            foreach (var other in playthrough.Goals)
                Same(track.Includes.CanInclude(node, track.Includes.GetNode(other.List.Definition, other.Definition)),
                    goal.CanInclude(other), $"{name} can include {other.Id.Title}");
            foreach (var card in playthrough.Cards)
                Same(track.Includes.CanInclude(node, track.Includes.GetCardNode(card.Id)), goal.CanInclude(card),
                    $"{name} can include card {card.Id}");
        }

        foreach (var card in playthrough.Cards)
        {
            var node = track.Includes.GetCardNode(card.Id);
            var name = $"card {card.Id}";
            var oldGoal = track.Includes.FindGoalOfCard(card.Id);
            Same(oldGoal is { } found ? new GoalId(found.List.File, found.Entry.Title) : (GoalId?)null, card.Goal?.Id,
                $"{name} goal");
            Same(string.Join("; ", track.Requirements.GetTotals(node)), string.Join("; ", card.GetTotals()),
                $"{name} totals");
            if (card.Goal is null)
            {
                var oldCards = track.Includes.GetDirectIncludes(node)
                    .Select(n => n.Entry is null ? n.Card! : $"goal of {n.Card}");
                Same(string.Join(", ", oldCards),
                    string.Join(", ", card.Includes.Select(c => c.Goal is null ? c.Id : $"goal of {c.Id}")),
                    $"{name} includes");
            }

            foreach (var other in playthrough.Cards)
                Same(track.Includes.CanInclude(node, track.Includes.GetCardNode(other.Id)), card.CanInclude(other),
                    $"{name} can include card {other.Id}");
            foreach (var goal in playthrough.Goals)
                Same(track.Includes.CanInclude(node, track.Includes.GetNode(goal.List.Definition, goal.Definition)),
                    card.CanInclude(goal), $"{name} can include {goal.Id.Title}");
        }
    }

    private static string Describe(IEnumerable<ItemShortfall> shortfalls) =>
        string.Join(" | ", shortfalls.Select(Describe));

    private static string Describe(ItemShortfall? shortfall) =>
        shortfall is null
            ? "none"
            : $"{shortfall.Item.Key} {shortfall.Have}/{shortfall.Total} counted={shortfall.Counted} consumed={shortfall.Consumed} optional={shortfall.Optional} " +
              $"links=[{string.Join(",", shortfall.Links.Select(l => l.Url))}] for=[{string.Join(",", shortfall.For)}] " +
              $"finished=[{string.Join(",", shortfall.ForFinished.Select(f => $"{f.List.File}:{f.Title}:{f.Amount}"))}]";

    private static (List<GoalListDefinition>, Progress, List<ReferenceItem>) Generate(Random random)
    {
        var lists = new List<GoalListDefinition>();
        var records = new List<GoalProgress>();
        var held = new Dictionary<string, int>();
        for (var l = 0; l < random.Next(1, 4); l++)
        {
            var file = $"list{l}.yaml";
            var titles = Titles.OrderBy(_ => random.Next()).Take(random.Next(1, Titles.Length + 1)).ToList();
            var goals = new List<GoalDefinition>();
            foreach (var title in titles)
            {
                var needs = Enumerable.Range(0, random.Next(0, 4)).Select(_ => new Requirement(
                        Items[random.Next(Items.Length)], random.Next(3) == 0 ? null : random.Next(1, 4),
                        random.Next(2) == 0,
                        [new ListLink(null, $"https://example.com/{random.Next(3)}")])
                    { GoalSpecific = random.Next(4) == 0, Optional = random.Next(3) == 0 }).ToList();
                var includes = Titles.Where(_ => random.Next(4) == 0).ToList();
                var card = random.Next(3) == 0
                    ? (random.Next(5) == 0 ? "missing" : CardIds[random.Next(CardIds.Length)])
                    : null;
                var goal = new GoalDefinition(title, [], "", needs) { List = file, Card = card, Includes = includes };
                goals.Add(goal);
                if (random.Next(4) > 0)
                {
                    var place = (GoalPlace)random.Next(3);
                    var spent = needs.Where(n => n.Optional && random.Next(2) == 0)
                        .Select(n => new SpentNeed(n.Name, random.Next(1, 3))).ToList();
                    records.Add(new GoalProgress(file, title, place) { Spent = spent });
                }

                foreach (var need in needs.Where(_ => random.Next(2) == 0))
                    held[goal.GetItemKey(need).Key] = random.Next(0, 4);
            }

            lists.Add(new GoalListDefinition(file, file, file, false, goals, []));
        }

        var cards = CardIds.Where(_ => random.Next(5) > 0)
            .Select(id => new ReferenceItem(id, null)
                { Id = id, Includes = CardIds.Append("missing").Where(_ => random.Next(3) == 0).ToList() })
            .ToList();
        return (lists, new Progress("main", held, records, []), cards);
    }
}