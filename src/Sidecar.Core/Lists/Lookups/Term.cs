namespace Sidecar.Core.Lists.Lookups;

/// <summary>The page that was found to be the right one for a name.</summary>
/// <param name="Site">The look-up site it stands in for, when the page is somewhere else.</param>
public sealed record Term(string Name, string Url, string? Site = null);
