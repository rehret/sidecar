namespace Sidecar.Core.Lists;

/// <summary>
/// Which goals and reference cards include which. A goal includes others by title in its own list; a card includes
/// other cards by id. A goal connected to a card includes what the card includes too.
/// </summary>
public sealed class IncludeGraph
{
    private readonly IReadOnlyList<GoalListDefinition> lists;
    private readonly GoalStatus status;
    private readonly Dictionary<string, IReadOnlyList<string>> cards;
    private readonly Dictionary<string, (GoalListDefinition List, GoalDefinition Entry)> goalByCard = new(StringComparer.OrdinalIgnoreCase);

    /// <param name="cards">The ids of the game's reference cards, each with the ids of the cards it includes.</param>
    public IncludeGraph(IReadOnlyList<GoalListDefinition> lists,
        GoalStatus status,
        IReadOnlyDictionary<string, IReadOnlyList<string>>? cards)
    {
        this.lists = lists;
        this.status = status;
        this.cards = new(cards ?? new Dictionary<string, IReadOnlyList<string>>(), StringComparer.OrdinalIgnoreCase);
        foreach (var goal in lists.AllGoals())
        {
            if (goal.Entry.Card is { } card) goalByCard.TryAdd(card, goal);
        }
    }

    /// <summary>The node for a goal. A card id that isn't among the game's cards is left out.</summary>
    public GoalNode GetNode(GoalListDefinition list, GoalDefinition goal)
    {
        var card = goal.Card is { } id && cards.ContainsKey(id) ? id : null;
        return new GoalNode(card, list, goal);
    }

    /// <summary>The node for a card, with the goal connected to it in this playthrough if there is one.</summary>
    public GoalNode GetCardNode(string id) =>
        goalByCard.TryGetValue(id, out var goal) ? new GoalNode(id, goal.List, goal.Entry) : new GoalNode(id);

    public (GoalListDefinition List, GoalDefinition Entry)? FindGoalOfCard(string? card) =>
        card is not null && goalByCard.TryGetValue(card, out var goal) ? goal : null;

    /// <summary>What a node includes directly, not what those include in turn.</summary>
    public IReadOnlyList<GoalNode> GetDirectIncludes(GoalNode node)
    {
        var byCard = node.Card is { } id && cards.TryGetValue(id, out var ids)
            ? ids.Where(cards.ContainsKey).Select(GetCardNode)
            : [];
        var byTitle = node.Entry?.Includes
            .Select(title => node.List!.Entries.FirstOrDefault(goal => Names.Same(goal.Title, title)))
            .OfType<GoalDefinition>()
            .Select(goal => GetNode(node.List!, goal)) ?? [];
        return byCard.Concat(byTitle).Where(included => included != node).Distinct().ToList();
    }

    /// <summary>Everything a node includes, at any depth. A loop written by hand stops where it started.</summary>
    public IReadOnlyList<GoalNode> GetAllIncludes(GoalNode node) => CollectIncludes(node, _ => true);

    /// <summary>
    /// What counts toward a node's totals. A goal in Later counts everything it includes; any other node skips
    /// included goals that are in Later.
    /// </summary>
    public IReadOnlyList<GoalNode> GetCountedIncludes(GoalNode node)
    {
        var countAll = node.Entry is null || IsInLater(node);
        return CollectIncludes(node, included => countAll || !IsInLater(included));
    }

    /// <summary>The nodes that include this one directly.</summary>
    public IReadOnlyList<GoalNode> GetIncludedBy(GoalNode node)
    {
        var goalNodes = lists.AllGoals().Select(goal => GetNode(goal.List, goal.Entry));
        var cardNodes = cards.Keys.Select(GetCardNode);
        return goalNodes.Concat(cardNodes).Distinct().Where(other => GetDirectIncludes(other).Contains(node)).ToList();
    }

    /// <summary>Whether one node can include another: not itself, and not something that already includes it.</summary>
    public bool CanInclude(GoalNode bigger, GoalNode smaller) =>
        bigger != smaller && !GetAllIncludes(smaller).Contains(bigger);

    private bool IsInLater(GoalNode node) =>
        node.Entry is not null && status.GetPlace(node.List!, node.Entry) == GoalPlace.Later;

    /// <summary>Walks everything a node includes, at any depth, going only into nodes <paramref name="follow"/> accepts.</summary>
    private List<GoalNode> CollectIncludes(GoalNode start, Func<GoalNode, bool> follow)
    {
        var seen = new HashSet<GoalNode> { start };
        var found = new List<GoalNode>();

        void Visit(GoalNode node)
        {
            foreach (var included in GetDirectIncludes(node))
            {
                if (!follow(included) || !seen.Add(included)) continue;
                found.Add(included);
                Visit(included);
            }
        }

        Visit(start);
        return found;
    }
}