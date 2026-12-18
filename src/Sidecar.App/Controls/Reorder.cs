namespace Sidecar.App.Controls;

/// <summary>A row dropped somewhere else in its list: the item, its place, and the place it should get.</summary>
public sealed record Reorder(object Item, int From, int To);
