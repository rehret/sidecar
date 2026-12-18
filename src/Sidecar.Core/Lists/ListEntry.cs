namespace Sidecar.Core.Lists;

public sealed record ListEntry(string Title, IReadOnlyList<ListLink> Links, string Notes, IReadOnlyList<Need> Needs);
