using Avalonia.Controls;
using Avalonia.Data.Converters;
using Avalonia.Interactivity;
using Sidecar.App.ViewModels;
using Sidecar.Core.Config;

namespace Sidecar.App.Views;

public partial class MainWindow : Window
{
    /// <summary>Shows a game by its display name in the picker.</summary>
    public static readonly IValueConverter GameName =
        new FuncValueConverter<object?, string>(o => o is GameEntry g ? g.DisplayName : "");

    public MainWindow() => InitializeComponent();

    private MainViewModel ViewModel => (MainViewModel)DataContext!;

    private void OnSettingsClick(object? sender, RoutedEventArgs e)
    {
        // Settings screens arrive in the settings phase.
    }
}
