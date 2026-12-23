using Avalonia;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Interactivity;
using Avalonia.Threading;
using Avalonia.VisualTree;
using CommunityToolkit.Mvvm.Input;
using Sidecar.App.Services.Dialogs;
using Sidecar.App.ViewModels.Settings;

namespace Sidecar.App.Views.Settings;

public partial class SettingsWindow : Window
{
    public SettingsWindow()
    {
        InitializeComponent();
        // On the way down: the list itself takes Enter and the arrows before they'd bubble back up.
        PageList.AddHandler(KeyDownEvent, OnPageKey, RoutingStrategies.Tunnel);
        AppList.AddHandler(KeyDownEvent, OnAppKey, RoutingStrategies.Tunnel);
        Opened += (_, _) =>
        {
            if (DataContext is not SettingsViewModel vm) return;
            var dialogs = DialogSet.ForWindow(this);
            vm.Questions = dialogs.Questions;
            vm.FilePickers = dialogs.FilePickers;
            vm.SettingsDialogs = dialogs.SettingsDialogs;
        };
    }

    private SettingsViewModel? ViewModel => DataContext as SettingsViewModel;

    private void OnPageDoubleTapped(object? sender, TappedEventArgs e) { if (!OnButton(e)) ViewModel?.EditPageCommand.Execute(null); }
    private void OnAppDoubleTapped(object? sender, TappedEventArgs e) { if (!OnButton(e)) ViewModel?.EditAppCommand.Execute(null); }

    private static bool OnButton(RoutedEventArgs e) => (e.Source as Visual)?.FindAncestorOfType<Button>(includeSelf: true) is not null;

    /// <summary>A move re-reads the game, which drops the focus; give it back so the arrow can be pressed again.</summary>
    private void OnMoved(object? sender, RoutedEventArgs e) => Dispatcher.UIThread.Post(() => (sender as Button)?.Focus(), DispatcherPriority.Background);

    private async void OnPageKey(object? sender, KeyEventArgs e)
    {
        if (ViewModel is { } vm) await OnRowKey((ListBox)sender!, e, vm.EditPageCommand, vm.RemovePageCommand, vm.MovePageUpCommand, vm.MovePageDownCommand);
    }

    private async void OnAppKey(object? sender, KeyEventArgs e)
    {
        if (ViewModel is { } vm) await OnRowKey((ListBox)sender!, e, vm.EditAppCommand, vm.RemoveAppCommand, vm.MoveAppUpCommand, vm.MoveAppDownCommand);
    }

    /// <summary>The row actions by keyboard: Tab goes past the rows' buttons.</summary>
    private static async Task OnRowKey(ListBox list, KeyEventArgs e, IAsyncRelayCommand edit, IAsyncRelayCommand remove, IRelayCommand up, IRelayCommand down)
    {
        if (list.SelectedItem is null || OnButton(e)) return;
        IRelayCommand? command = (e.Key, e.KeyModifiers) switch
        {
            (Key.Enter or Key.F2, KeyModifiers.None) => edit,
            (Key.Delete, KeyModifiers.None) => remove,
            (Key.Up, KeyModifiers.Alt) => up,
            (Key.Down, KeyModifiers.Alt) => down,
            _ => null,
        };
        if (command is null) return;
        e.Handled = true;
        if (command is IAsyncRelayCommand slow) await slow.ExecuteAsync(null);
        else command.Execute(null);
        // The list was rebuilt; put the focus back on the selected row once it's drawn.
        Dispatcher.UIThread.Post(() => (list.ContainerFromIndex(list.SelectedIndex) ?? list).Focus(), DispatcherPriority.Background);
    }
}
