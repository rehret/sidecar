using Sidecar.Core.Lists.Goals;

namespace Sidecar.Core.Lists;

/// <summary>Lookups over a playthrough's lists.</summary>
public static class GoalLists
{
    /// <summary>Every goal in every list, in list order, each with its list.</summary>
    public static IEnumerable<(GoalListDefinition List, GoalDefinition Entry)> AllGoals(this IEnumerable<GoalListDefinition> lists) =>
        lists.SelectMany(list => list.Goals.Select(goal => (List: list, Entry: goal)));

    /// <summary>The list a goal is in, or null when that list isn't among these.</summary>
    public static GoalListDefinition? FindListOf(this IEnumerable<GoalListDefinition> lists, GoalDefinition goal) =>
        lists.FirstOrDefault(list => string.Equals(list.File, goal.List, StringComparison.OrdinalIgnoreCase));
}