namespace Sidecar.Core.Lists;

/// <summary>What finishing an entry changed, so it can be undone.</summary>
/// <param name="Spent">The used-up needs it took off what's had, by name, with the day they were got.</param>
/// <param name="Before">Where the entry stood, or null when nothing was recorded.</param>
public sealed record Finished(GameList List, string Title, IReadOnlyList<(string Name, int Amount, DateOnly? Date)> Spent, EntryProgress? Before);
