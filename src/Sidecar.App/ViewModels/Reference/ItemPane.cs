namespace Sidecar.App.ViewModels.Reference;

/// <summary>A pane showing one thing.</summary>
public sealed class ItemPane<T>(T item) : PaneNode<T> where T : class
{
    public T Item { get; internal set; } = item;
}
