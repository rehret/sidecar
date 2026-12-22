namespace Sidecar.Core.Lists;

/// <summary>What doesn't add up in a playthrough's files, usually because something was edited outside Sidecar.</summary>
public sealed class ProgressAudit(IReadOnlyList<GoalListDefinition> lists, Progress progress, RequirementMath requirements)
{
    /// <summary>Names that some goals keep and others consume. They count as consumed until the user settles it.</summary>
    public IReadOnlyList<string> FindConsumedConflicts() =>
        requirements.GetSharedRequirements()
            .Where(r => !r.Consumed && requirements.IsConsumedName(r.Name))
            .Select(r => r.Name)
            .DistinctBy(Names.Key)
            .ToList();

    /// <summary>Cards that more than one goal names. Only the first of those goals counts as connected to the card.</summary>
    public IReadOnlyList<(string Card, IReadOnlyList<(GoalListDefinition List, GoalDefinition Entry)> Goals)> FindSharedCards() =>
        lists.AllGoals()
            .Where(goal => goal.Entry.Card is not null)
            .GroupBy(goal => goal.Entry.Card!, StringComparer.OrdinalIgnoreCase)
            .Where(group => group.Count() > 1)
            .Select(group => (group.Key, (IReadOnlyList<(GoalListDefinition, GoalDefinition)>)group.ToList()))
            .ToList();

    /// <summary>Items held that no goal in this playthrough requires, perhaps because they were renamed outside Sidecar.</summary>
    public IReadOnlyList<ItemKey> FindUnneededHeld()
    {
        // A list that couldn't be read may require them.
        if (lists.Any(list => !list.Readable)) return [];
        var required = lists.AllGoals().SelectMany(goal => goal.Entry.Needs.Select(goal.Entry.GetItemKey)).ToHashSet();
        return progress.Held.Where(item => !required.Contains(item)).ToList();
    }

    /// <summary>
    /// Progress records for lists that are gone. A record that only says "working" holds nothing worth keeping, so
    /// it's left out.
    /// </summary>
    public IReadOnlyList<GoalProgress> FindOrphanedProgress() =>
        progress.Entries
            .Where(record => !record.IsPlain && !lists.Any(list =>
                string.Equals(list.File, record.List, StringComparison.OrdinalIgnoreCase)))
            .ToList();

    /// <summary>Progress records for goals that are no longer in a list, perhaps because they were renamed outside Sidecar.</summary>
    public IReadOnlyList<GoalProgress> FindLeftoverProgress(GoalListDefinition list)
    {
        if (!list.Readable) return [];
        return progress.Entries
            .Where(record => !record.IsPlain
                             && string.Equals(record.List, list.File, StringComparison.OrdinalIgnoreCase)
                             && !list.Entries.Any(goal => Names.Same(goal.Title, record.Title)))
            .ToList();
    }
}