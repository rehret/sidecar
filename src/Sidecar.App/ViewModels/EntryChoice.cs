using Sidecar.Core.Lists;

namespace Sidecar.App.ViewModels;

/// <summary>An entry a need can be added to.</summary>
public sealed record EntryChoice(string ListFile, string Title)
{
    public EntryId Id => new(ListFile, Title);
}
