using CommunityToolkit.Mvvm.Input;

namespace Sidecar.App.ViewModels;

/// <summary>An unfinished entry on home, with how far along it is.</summary>
public sealed partial class GoalViewModel(string title, string detail, double share, Action open)
{
    public string Title => title;
    public string Detail => detail;
    public double Share => share;
    [RelayCommand] private void Open() => open();
}
