using Sidecar.Core.Lists.Goals;

namespace Sidecar.Core.Lists;

/// <summary>A list in a playthrough: what its file says, with its goals.</summary>
public sealed class GoalList
{
    internal GoalList(GoalListDefinition definition, Playthrough playthrough)
    {
        Definition = definition;
        Playthrough = playthrough;
        Goals = definition.Goals.Select(entry => new Goal(entry, this)).ToList();
    }

    public GoalListDefinition Definition { get; }
    public Playthrough Playthrough { get; }
    public IReadOnlyList<Goal> Goals { get; }

    /// <summary>The first goal in this list with the title, ignoring case and extra spaces.</summary>
    public Goal? FindGoal(string title) => Goals.FirstOrDefault(goal => Names.Same(goal.Definition.Title, title));
}