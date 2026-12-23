using Sidecar.Core.Lists.Needs;

namespace Sidecar.Core.Lists.Goals;

public sealed record GoalDefinition(string Title, IReadOnlyList<ListLink> Links, string Notes, IReadOnlyList<Requirement> Needs)
{
    /// <summary>The file name of its list.</summary>
    public string List { get; init; } = "";

    /// <summary>The id of the reference card it's connected to.</summary>
    public string? Card { get; init; }

    /// <summary>The name to look it up by, when that isn't the title.</summary>
    public string? Lookup { get; init; }

    /// <summary>Titles of entries in the same list that are part of this one. Cards hold it when both have one.</summary>
    public IReadOnlyList<string> Includes { get; init; } = [];

    public string LookupName => Lookup ?? Title;

    /// <summary>Which item a requirement of this goal is about. A goal-specific one is keyed to this goal.</summary>
    public ItemKey GetItemKey(Requirement requirement) =>
        requirement.GoalSpecific ? new ItemKey(requirement.Name, List, Title) : requirement.Name;
}