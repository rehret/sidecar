using CommunityToolkit.Mvvm.Input;

namespace Sidecar.App.ViewModels.Home;

/// <summary>Someone named with an @ in the journal.</summary>
public sealed partial class PersonViewModel(HomeViewModel home, string name, bool isShown)
{
    public string Name => name;
    /// <summary>Everything that makes this person differ from another. The lines have rows of their own.</summary>
    public object Shows => (name, isShown);
    public bool IsShown => isShown;
    [RelayCommand] private void Toggle() => home.ShowPerson(isShown ? null : name);
}
