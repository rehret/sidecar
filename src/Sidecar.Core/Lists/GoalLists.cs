namespace Sidecar.Core.Lists;

/// <summary>Lookups over a playthrough's lists.</summary>
public static class GoalLists
{
    /// <summary>Every goal in every list, in list order, each with its list.</summary>
    public static IEnumerable<(GoalList List, Goal Entry)> AllGoals(this IEnumerable<GoalList> lists) =>
        lists.SelectMany(list => list.Entries.Select(goal => (List: list, Entry: goal)));

    /// <summary>The list a goal is in, or null when that list isn't among these.</summary>
    public static GoalList? FindListOf(this IEnumerable<GoalList> lists, Goal goal) =>
        lists.FirstOrDefault(list => string.Equals(list.File, goal.List, StringComparison.OrdinalIgnoreCase));
}