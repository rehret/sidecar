using CommunityToolkit.Mvvm.Input;
using Sidecar.Core.Lists;

namespace Sidecar.App.ViewModels.Lists;

/// <summary>A goal for later that can be started, where nothing is being worked on.</summary>
public sealed partial class StartRowViewModel(ListsViewModel owner, GoalListDefinition list, string title, string? listName)
{
    /// <summary>Everything that makes this row differ from another.</summary>
    public object Shows => (list.File, title, listName);
    public string Title => title;
    public string? ListName => listName;
    [RelayCommand] private void Start() => owner.Start(list, title);
}
