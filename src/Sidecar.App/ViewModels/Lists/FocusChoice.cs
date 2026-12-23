using Sidecar.Core.Lists.Goals;

namespace Sidecar.App.ViewModels.Lists;

/// <summary>What "Still needed" is narrowed to: one entry, or everything.</summary>
/// <param name="ListName">The entry's list, when the game has more than one.</param>
public sealed record FocusChoice(GoalId? Id, string Label, string? ListName = null);
