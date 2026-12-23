namespace Sidecar.Core.Lists.Goals;

/// <summary>An entry by the file name of its list and its title.</summary>
public readonly record struct GoalId
{
    public GoalId(string list, string title) => (List, Title) = (list.ToLowerInvariant(), Names.Key(title));
    public string List { get; }
    public string Title { get; }
}
