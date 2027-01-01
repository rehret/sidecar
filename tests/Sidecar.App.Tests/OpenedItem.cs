using Sidecar.App.ViewModels.Reference;

namespace Sidecar.App.Tests;

/// <summary>The one item open in Reference, for tests that open one at a time.</summary>
internal static class OpenedItem
{
    public static ReferenceItemViewModel? Opened(this ReferenceViewModel reference) => reference.Panes.Panes.SingleOrDefault()?.Item;
}
