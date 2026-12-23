using CommunityToolkit.Mvvm.Input;

namespace Sidecar.App.ViewModels.Reference;

/// <summary>A tag in a card's menu, on or off for that card. The last row asks for a new one.</summary>
public sealed partial class TagChoiceViewModel(string name, bool isOn, Func<Task> pick)
{
    public string Name => name;
    public bool IsOn => isOn;
    [RelayCommand] private Task Pick() => pick();
}
