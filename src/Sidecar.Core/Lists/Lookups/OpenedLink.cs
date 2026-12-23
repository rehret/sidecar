using Sidecar.Core.Lists.Goals;

namespace Sidecar.Core.Lists.Lookups;

/// <summary>Where a link leads, once what's known about names is taken into account.</summary>
/// <param name="For">The name it was found by.</param>
/// <param name="Site">What the site that name was looked up at is called.</param>
/// <param name="IsWrong">It's opened to find the right page instead.</param>
public sealed record OpenedLink(ListLink Link, string? For = null, string? Site = null, bool IsWrong = false);
