using Avalonia.Automation;
using Avalonia.Controls;
using Avalonia.Data.Converters;
using Avalonia.Input;
using Avalonia.Interactivity;
using Sidecar.App.Services;
using Sidecar.App.ViewModels;
using Sidecar.Core.Config;

namespace Sidecar.App.Views;

public partial class MainWindow : Window
{
    /// <summary>Shows a game by its display name in the picker.</summary>
    public static readonly IValueConverter GameName =
        new FuncValueConverter<object?, string>(o => o is GameEntry g ? g.DisplayName : "");

    private readonly string? layoutPath;
    private WindowLayout layout;

    public MainWindow() : this(null) { }

    public MainWindow(string? layoutPath)
    {
        this.layoutPath = layoutPath;
        layout = layoutPath is null ? new WindowLayout() : WindowLayout.Load(layoutPath);
        InitializeComponent();
        WindowFrame.Match(this);
        Width = layout.Width;
        Height = layout.Height;
        if (layout.Maximized) WindowState = WindowState.Maximized;
        ApplyLayout();

        Opened += (_, _) => ViewModel.Notes.Dialogs = new AvaloniaDialogs(this);
        Closing += (_, _) =>
        {
            ViewModel.Notes.Dispose();
            SaveLayout();
        };
        DataContextChanged += (_, _) =>
        {
            if (DataContext is not MainViewModel vm) return;
            vm.Notes.PropertyChanged += (_, e) => { if (e.PropertyName == nameof(NotesViewModel.HasGame)) ApplyLayout(); };
            ApplyLayout();
        };
    }

    private MainViewModel ViewModel => (MainViewModel)DataContext!;

    private ColumnDefinition NotesColumn => Columns.ColumnDefinitions[3];

    /// <summary>Opens or closes the side columns. The notes also stay away until there's a game to keep notes for.</summary>
    private void ApplyLayout()
    {
        KeepNotesWidth();
        var notes = layout.NotesOpen && (DataContext as MainViewModel)?.Notes.HasGame == true;
        Columns.ColumnDefinitions[0].Width = new GridLength(layout.SidebarOpen ? WindowLayout.SidebarWidth : 0);
        Columns.ColumnDefinitions[1].MinWidth = WindowLayout.MinPageWidth;
        Columns.ColumnDefinitions[2].Width = new GridLength(notes ? 5 : 0);
        NotesColumn.MinWidth = notes ? WindowLayout.MinNotesWidth : 0;
        NotesColumn.Width = new GridLength(notes ? layout.NotesWidth : 0);
        Sidebar.IsVisible = layout.SidebarOpen;
        NotesSplitter.IsVisible = NotesSide.IsVisible = notes;
        Label(SidebarToggle, layout.SidebarOpen ? "Hide sidebar" : "Show sidebar");
        Label(NotesToggle, layout.NotesOpen ? "Hide notes" : "Show notes");
    }

    private static void Label(Button button, string text)
    {
        ToolTip.SetTip(button, text);
        AutomationProperties.SetName(button, text);
    }

    /// <summary>The splitter changes the column directly; take its width over before closing or saving.</summary>
    private void KeepNotesWidth()
    {
        if (NotesSide.IsVisible && NotesSide.Bounds.Width > 0) layout = layout with { NotesWidth = NotesSide.Bounds.Width };
    }

    private void SaveLayout()
    {
        if (layoutPath is null) return;
        KeepNotesWidth();
        // A maximized or minimized window's size isn't the one to go back to.
        if (WindowState == WindowState.Normal) layout = layout with { Width = ClientSize.Width, Height = ClientSize.Height };
        if (WindowState != WindowState.Minimized) layout = layout with { Maximized = WindowState == WindowState.Maximized };
        layout.Save(layoutPath);
    }

    private void OnSidebarToggle(object? sender, RoutedEventArgs e)
    {
        layout = layout with { SidebarOpen = !layout.SidebarOpen };
        ApplyLayout();
    }

    private void OnNotesToggle(object? sender, RoutedEventArgs e)
    {
        KeepNotesWidth();
        layout = layout with { NotesOpen = !layout.NotesOpen };
        ApplyLayout();
    }

    private void OnBack(object? sender, RoutedEventArgs e) => Host.GoBack();
    private void OnForward(object? sender, RoutedEventArgs e) => Host.GoForward();
    private void OnReloadPage(object? sender, RoutedEventArgs e) => Host.Reload();
    private void OnHome(object? sender, RoutedEventArgs e) => Host.GoHome();
    private void OnPageBarEntered(object? sender, PointerEventArgs e) => Host.RefreshState();

    private void OnOpenInBrowser(object? sender, RoutedEventArgs e)
    {
        Host.RefreshState();
        if (ViewModel.SelectedPage is { } page) _ = Launcher.LaunchUriAsync(page.Current);
    }

    private async void OnSettingsClick(object? sender, RoutedEventArgs e)
    {
        var current = ViewModel.SelectedGame?.FolderName;
        // Let go of the open note and its folder watcher, so the game can be renamed or deleted.
        ViewModel.Notes.Detach();
        var settings = new SettingsViewModel(ViewModel.SettingsStore, current);
        await new SettingsWindow { DataContext = settings }.ShowDialog(this);
        ViewModel.Reload(selectFolder: settings.FinalFolder(current), launchAutostart: false);
    }
}
