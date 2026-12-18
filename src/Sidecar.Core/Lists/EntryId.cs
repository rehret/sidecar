namespace Sidecar.Core.Lists;

/// <summary>An entry by the file name of its list and its title.</summary>
public readonly record struct EntryId
{
    public EntryId(string list, string title) => (List, Title) = (list.ToLowerInvariant(), Names.Key(title));
    public string List { get; }
    public string Title { get; }
}
