namespace Sidecar.Core.Lists;

/// <summary>Where a link leads, once what's known about names is taken into account.</summary>
/// <param name="Ask">The name it was looked up by, when nobody has said yet that this finds the right page.</param>
/// <param name="KeptFor">The name this page was kept for.</param>
public sealed record OpenedLink(ListLink Link, string? Ask = null, string? KeptFor = null);
