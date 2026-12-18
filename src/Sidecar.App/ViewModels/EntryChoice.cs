using Sidecar.Core.Lists;

namespace Sidecar.App.ViewModels;

/// <summary>An entry a need can be added to.</summary>
/// <param name="ListName">The entry's list, when the game has more than one.</param>
public sealed record EntryChoice(string ListFile, string Title, string? ListName = null)
{
    public EntryId Id => new(ListFile, Title);
}
