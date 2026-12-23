using Sidecar.Core.Lists.Goals;

namespace Sidecar.App.ViewModels.Lists;

/// <summary>An entry a need can be added to.</summary>
/// <param name="ListName">The entry's list, when the game has more than one.</param>
public sealed record GoalChoice(string ListFile, string Title, string? ListName = null)
{
    public GoalId Id => new(ListFile, Title);
}
