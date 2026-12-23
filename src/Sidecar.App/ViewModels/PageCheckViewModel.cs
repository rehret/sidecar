using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using Sidecar.App.ViewModels.Lists;
using Sidecar.Core.Lists.Lookups;

namespace Sidecar.App.ViewModels;

/// <summary>For a page that was found by name: lets another page take its place when it's the wrong one.</summary>
public sealed partial class PageCheckViewModel(string name, string? site, bool isWrong, ListsViewModel lists) : ObservableObject
{
    public static PageCheckViewModel? For(OpenedLink opened, ListsViewModel lists) => opened.For is { } name ? new PageCheckViewModel(name, opened.Site, opened.IsWrong, lists) : null;

    /// <summary>It's the wrong one, and the right one is being looked for.</summary>
    [ObservableProperty] private bool isFinding = isWrong;

    public string Text => $"Go to the right page for {name}, then use it.";

    /// <summary>Opening the name goes straight to this address from now on.</summary>
    public void Keep(string address)
    {
        if (lists.KeepPage(name, site, address)) IsFinding = false;
    }

    [RelayCommand] private void Find() => IsFinding = true;
    [RelayCommand] private void Cancel() => IsFinding = false;
}
