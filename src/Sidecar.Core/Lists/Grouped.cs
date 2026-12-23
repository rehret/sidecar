using Sidecar.Core.Lists.Goals;

namespace Sidecar.Core.Lists;

/// <summary>The files that grouping entries under a goal wrote, so it can be undone.</summary>
public sealed record Grouped(string Goal, IReadOnlyList<(string Path, byte[] Before, byte[] After)> Files);
