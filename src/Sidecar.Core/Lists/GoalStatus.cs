namespace Sidecar.Core.Lists;

/// <summary>Where each goal in a playthrough stands: finished, in Later, or being worked on.</summary>
public sealed class GoalStatus
{
    private readonly IReadOnlyList<GoalList> lists;
    private readonly Dictionary<GoalId, GoalProgress> progressById = [];

    public GoalStatus(IReadOnlyList<GoalList> lists, Progress progress)
    {
        this.lists = lists;
        foreach (var record in progress.Entries) progressById[new GoalId(record.List, record.Title)] = record;
    }

    public GoalProgress? FindProgress(GoalList list, Goal goal) =>
        progressById.GetValueOrDefault(new GoalId(list.File, goal.Title));

    /// <summary>A goal with no progress record counts as being worked on.</summary>
    public GoalPlace GetPlace(GoalList list, Goal goal) => FindProgress(list, goal)?.Place ?? GoalPlace.Working;

    public bool IsFinished(GoalList list, Goal goal) => GetPlace(list, goal) == GoalPlace.Finished;

    public IEnumerable<(GoalList List, Goal Entry)> GetUnfinishedGoals() =>
        lists.AllGoals().Where(goal => !IsFinished(goal.List, goal.Entry));

    public IEnumerable<(GoalList List, Goal Entry)> GetFinishedGoals() =>
        lists.AllGoals().Where(goal => IsFinished(goal.List, goal.Entry));

    /// <summary>Every goal that isn't finished or in Later.</summary>
    public IEnumerable<(GoalList List, Goal Entry)> GetActiveGoals() =>
        lists.AllGoals().Where(goal => GetPlace(goal.List, goal.Entry) == GoalPlace.Working);
}