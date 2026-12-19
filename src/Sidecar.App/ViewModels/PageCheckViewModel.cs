using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using Sidecar.Core.Lists;

namespace Sidecar.App.ViewModels;

/// <summary>Asks, above a page that was found by name, whether it's the right one, and keeps the answer.</summary>
public sealed partial class PageCheckViewModel(string name, bool isKept, ListsViewModel lists) : ObservableObject
{
    public static PageCheckViewModel? For(OpenedLink opened, ListsViewModel lists) => (opened.Ask ?? opened.KeptFor) is { } name ? new PageCheckViewModel(name, opened.Ask is null, lists) : null;

    /// <summary>The page is the one that was kept.</summary>
    [ObservableProperty, NotifyPropertyChangedFor(nameof(Text), nameof(IsAsking))] private bool isKept = isKept;
    /// <summary>It's the wrong one, and the right one is being looked for.</summary>
    [ObservableProperty, NotifyPropertyChangedFor(nameof(Text), nameof(IsAsking))] private bool isFinding;

    public bool IsAsking => !IsKept && !IsFinding;
    public string Text => IsFinding ? $"Go to the right page for {name}, then keep it." : $"Is this the right page for {name}?";

    /// <summary>Opening the name goes straight to this address from now on.</summary>
    public void Keep(string address)
    {
        if (lists.KeepPage(name, address)) (IsFinding, IsKept) = (false, true);
    }

    [RelayCommand] private void Find() => (IsKept, IsFinding) = (false, true);
}
