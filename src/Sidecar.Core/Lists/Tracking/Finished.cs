using Sidecar.Core.Lists.Needs;

namespace Sidecar.Core.Lists.Tracking;

/// <summary>What finishing an entry changed, so it can be undone.</summary>
/// <param name="Spent">The used-up needs it took off what's had, with the day they were got.</param>
/// <param name="Before">Where the entry stood, or null when nothing was recorded.</param>
public sealed record Finished(GoalListDefinition List, string Title, IReadOnlyList<(ItemKey Need, int Amount, DateOnly? Date)> Spent, GoalProgress? Before);
