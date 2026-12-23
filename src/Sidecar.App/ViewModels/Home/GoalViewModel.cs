using CommunityToolkit.Mvvm.Input;

namespace Sidecar.App.ViewModels.Home;

/// <summary>An unfinished entry on home, with how far along it is.</summary>
public sealed partial class GoalViewModel(string file, string title, string detail, double share, Action open)
{
    /// <summary>Everything that makes this row differ from another.</summary>
    public object Shows => (file, title, detail, share);
    public string File => file;
    public string Title => title;
    public string Detail => detail;
    public double Share => share;
    [RelayCommand] private void Open() => open();
}
