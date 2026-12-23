using CommunityToolkit.Mvvm.Input;

namespace Sidecar.App.ViewModels.Lists;

/// <summary>A need that some entries keep and others use up, with the two ways to settle it.</summary>
public sealed partial class DisagreementViewModel(ListsViewModel owner, string name)
{
    public string Name => name;
    public string Text => $"Some entries keep \"{name}\", others use it up. Until that's settled, it counts as used up.";
    [RelayCommand] private void Keep() => owner.Do(() => owner.ListEditor.SetUsedUp(name, false));
    [RelayCommand] private void UseUp() => owner.Do(() => owner.ListEditor.SetUsedUp(name, true));
}
