namespace Sidecar.App.Services;

/// <summary>Which entries become needs, and of what.</summary>
public sealed record GroupChoice(IReadOnlyList<string> Titles, string Goal);
