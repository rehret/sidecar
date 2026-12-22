namespace Sidecar.Core.Lists;

/// <summary>
/// A playthrough's lists and progress as read from its files, with the questions that can be asked about them. It
/// never changes anything; changes go through ListEditor.
/// </summary>
public sealed class Tracker
{
    /// <param name="cards">The ids of the game's reference cards, each with the ids of the cards it includes.</param>
    public Tracker(IReadOnlyList<GoalListDefinition> lists,
        Progress state,
        IReadOnlyDictionary<string, IReadOnlyList<string>>? cards = null)
    {
        Lists = lists;
        State = state;
        Status = new GoalStatus(lists, state);
        Includes = new IncludeGraph(lists, Status, cards);
        Requirements = new RequirementMath(lists, state, Status, Includes);
        Audit = new ProgressAudit(lists, state, Requirements);
    }

    public IReadOnlyList<GoalListDefinition> Lists { get; }
    public Progress State { get; }

    /// <summary>Where each goal stands: finished, in Later, or being worked on.</summary>
    public GoalStatus Status { get; }

    /// <summary>Which goals and cards include which.</summary>
    public IncludeGraph Includes { get; }

    /// <summary>What goals require, what's held, and what's missing.</summary>
    public RequirementMath Requirements { get; }

    /// <summary>What doesn't add up in the files.</summary>
    public ProgressAudit Audit { get; }
}