using Sidecar.Core.Lists.Goals;
using Sidecar.Core.Lists.Needs;

namespace Sidecar.Core.Lists.Tracking;

/// <summary>What doesn't add up in a playthrough's files, usually because something was edited outside Sidecar.</summary>
public sealed class ProgressAudit(Playthrough playthrough)
{
    /// <summary>Names that some goals keep and others consume. They count as consumed until the user settles it.</summary>
    public IReadOnlyList<string> FindConsumedConflicts() =>
        playthrough.GetSharedRequirements()
            .Where(requirement => !requirement.Consumed && playthrough.IsConsumedName(requirement.Name))
            .Select(requirement => requirement.Name)
            .DistinctBy(Names.Key)
            .ToList();

    /// <summary>Cards that more than one goal names. Only the first of those goals counts as connected to the card.</summary>
    public IReadOnlyList<(string Card, IReadOnlyList<Goal> Goals)> FindSharedCards() =>
        playthrough.Goals
            .Where(goal => goal.Definition.Card is not null)
            .GroupBy(goal => goal.Definition.Card!, StringComparer.OrdinalIgnoreCase)
            .Where(group => group.Count() > 1)
            .Select(group => (group.Key, (IReadOnlyList<Goal>)group.ToList()))
            .ToList();

    /// <summary>Items held that no goal in this playthrough requires, perhaps because they were renamed outside Sidecar.</summary>
    public IReadOnlyList<ItemKey> FindUnneededHeld()
    {
        // A list that couldn't be read may require them.
        if (playthrough.Lists.Any(list => !list.Definition.Readable)) return [];
        var required = playthrough.Goals
            .SelectMany(goal => goal.Definition.Needs.Select(goal.Definition.GetItemKey))
            .ToHashSet();
        return playthrough.Progress.Held.Where(item => !required.Contains(item)).ToList();
    }

    /// <summary>
    /// Progress records for lists that are gone. A record that only says "working" holds nothing worth keeping, so
    /// it's left out.
    /// </summary>
    public IReadOnlyList<GoalProgress> FindOrphanedProgress() =>
        playthrough.Progress.Entries
            .Where(record => !record.IsPlain)
            .Where(record => !playthrough.Lists.Any(list =>
                string.Equals(list.Definition.File, record.List, StringComparison.OrdinalIgnoreCase)))
            .ToList();

    /// <summary>Progress records for goals that are no longer in a list, perhaps because they were renamed outside Sidecar.</summary>
    public IReadOnlyList<GoalProgress> FindLeftoverProgress(GoalList list)
    {
        if (!list.Definition.Readable) return [];
        return playthrough.Progress.Entries
            .Where(record => !record.IsPlain)
            .Where(record => string.Equals(record.List, list.Definition.File, StringComparison.OrdinalIgnoreCase))
            .Where(record => list.FindGoal(record.Title) is null)
            .ToList();
    }
}