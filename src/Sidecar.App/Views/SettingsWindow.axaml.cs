using Avalonia.Controls;
using Avalonia.Input;
using Sidecar.App.Services;
using Sidecar.App.ViewModels;

namespace Sidecar.App.Views;

public partial class SettingsWindow : Window
{
    public SettingsWindow()
    {
        InitializeComponent();
        WindowFrame.Match(this);
        Opened += (_, _) => { if (DataContext is SettingsViewModel vm) vm.Dialogs = new AvaloniaDialogs(this); };
    }

    private SettingsViewModel? ViewModel => DataContext as SettingsViewModel;

    private void OnPageDoubleTapped(object? sender, TappedEventArgs e) => ViewModel?.EditPageCommand.Execute(null);
    private void OnAppDoubleTapped(object? sender, TappedEventArgs e) => ViewModel?.EditAppCommand.Execute(null);
}
