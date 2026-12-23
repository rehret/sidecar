using CommunityToolkit.Mvvm.Input;

namespace Sidecar.App.ViewModels.Reference;

/// <summary>A filter above the reference cards.</summary>
/// <param name="name">What it's called on screen.</param>
/// <param name="count">How many items it has, or null to leave that out.</param>
public sealed partial class FilterChipViewModel(string name, int? count, bool isOn, Action pick)
{
    public string Name => name;
    public string? Count => count?.ToString();
    public bool IsOn => isOn;
    /// <summary>Everything that makes this chip differ from another.</summary>
    public object Shows => (name, count, isOn);
    [RelayCommand] private void Pick() => pick();
}
