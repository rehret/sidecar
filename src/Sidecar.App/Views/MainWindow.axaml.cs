using Avalonia.VisualTree;
using Avalonia.Input;
using Avalonia;
using Avalonia.Automation;
using Avalonia.Controls;
using Avalonia.Data.Converters;
using Avalonia.Interactivity;
using Avalonia.Threading;
using Sidecar.App.Services;
using Sidecar.App.ViewModels;
using Sidecar.Core.Config;

namespace Sidecar.App.Views;

public partial class MainWindow : Window
{
    /// <summary>Shows a game by its display name in the picker.</summary>
    public static readonly IValueConverter GameName =
        new FuncValueConverter<object?, string>(o => o is GameEntry g ? g.DisplayName : "");

    /// <summary>What the minimize, maximize and close buttons take up, at the right end of the top bar.</summary>
    public const double WindowButtonsWidth = 140;

    private readonly string? layoutPath;
    private WindowLayout layout;
    private double drawnNotesWidth;

    public MainWindow() : this(null) { }

    public MainWindow(string? layoutPath)
    {
        this.layoutPath = layoutPath;
        layout = layoutPath is null ? new WindowLayout() : WindowLayout.Load(layoutPath);
        InitializeComponent();
        Width = layout.Width;
        Height = layout.Height;
        if (layout.Maximized) WindowState = WindowState.Maximized;
        ApplyLayout();

        Opened += (_, _) => ViewModel.Dialogs = new AvaloniaDialogs(this);
        SizeChanged += (_, _) => { ApplyLayout(); RememberWindow(); };
        PropertyChanged += (_, e) => { if (e.Property == WindowStateProperty) RememberWindow(); };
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
        Columns.ColumnDefinitions[2].Width = new GridLength(notes ? WindowLayout.SplitterWidth : 0);
        NotesColumn.MinWidth = notes ? WindowLayout.MinNotesWidth : 0;
        drawnNotesWidth = notes ? layout.NotesWidthIn(IsVisible ? ClientSize.Width : layout.Width) : 0;
        NotesColumn.Width = new GridLength(drawnNotesWidth);
        Sidebar.IsVisible = layout.SidebarOpen;
        GameTitle.IsVisible = !layout.SidebarOpen;
        NotesSplitter.IsVisible = NotesSide.IsVisible = notes;
        // Whichever bar is rightmost leaves room for the window's own buttons.
        PageBar.Padding = new Thickness(6, 0, notes ? 6 : WindowButtonsWidth, 0);
        NotesSide.HeaderRoom = WindowButtonsWidth;
        Label(SidebarToggle, layout.SidebarOpen ? "Hide sidebar" : "Show sidebar");
        Label(NotesToggle, layout.NotesOpen ? "Hide notes" : "Show notes");
    }

    private static void Label(Button button, string text)
    {
        ToolTip.SetTip(button, text);
        AutomationProperties.SetName(button, text);
    }

    /// <summary>
    /// The splitter changes the column directly; take its width over before setting it again.
    /// Only a drag counts: a width that merely shrank to fit isn't what the user asked for.
    /// </summary>
    private void KeepNotesWidth()
    {
        if (NotesSide.IsVisible && Math.Abs(NotesColumn.Width.Value - drawnNotesWidth) > 0.5)
            layout = layout with { NotesWidth = drawnNotesWidth = NotesColumn.Width.Value };
    }

    /// <summary>
    /// Notes the size and state to come back to. Posted, because while maximizing, the new size can
    /// arrive before the new state, and the maximized size isn't the one to keep.
    /// </summary>
    private void RememberWindow() => Dispatcher.UIThread.Post(() =>
    {
        if (!IsVisible) return;
        if (WindowState == WindowState.Normal) layout = layout with { Width = ClientSize.Width, Height = ClientSize.Height };
        if (WindowState != WindowState.Minimized) layout = layout with { Maximized = WindowState == WindowState.Maximized };
    });

    private void SaveLayout()
    {
        if (layoutPath is null) return;
        KeepNotesWidth();
        layout = layout with { LastGame = ViewModel.SelectedGame?.FolderName ?? (ViewModel.HasGames ? null : layout.LastGame) };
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

    private async void OnOpenInBrowser(object? sender, RoutedEventArgs e)
    {
        await Host.RefreshState();
        if (ViewModel.SelectedPage is { } page) _ = Launcher.LaunchUriAsync(page.Current);
    }

    private async void OnSettingsClick(object? sender, RoutedEventArgs e)
    {
        var current = ViewModel.SelectedGame?.FolderName;
        // Let go of the open note and its folder watcher, so the game can be renamed or deleted.
        ViewModel.Notes.Detach();
        var settings = new SettingsViewModel(ViewModel.SettingsStore, current);
        await new SettingsWindow { DataContext = settings }.ShowDialog(this);
        ViewModel.Reload(selectFolder: settings.FinalFolder(current ?? settings.AddedFolder), launchAutostart: false);
    }

    private static T? ItemOf<T>(object? sender) where T : class => (sender as Control)?.DataContext as T;

    /// <summary>The menu belongs to the whole row, so the keyboard's menu key finds it too.</summary>
    private void OnPageMenu(object? sender, ContextRequestedEventArgs e)
    {
        if ((e.Source as Visual)?.FindAncestorOfType<ListBoxItem>(includeSelf: true) is not { DataContext: PageViewModel page } row) return;
        var edit = new MenuItem { Header = "Edit..." };
        var remove = new MenuItem { Header = "Remove..." };
        edit.Click += async (_, _) => await ViewModel.EditPage(page);
        remove.Click += async (_, _) => await ViewModel.RemovePage(page);
        new MenuFlyout { Items = { edit, remove } }.ShowAt(row, showAtPointer: e.TryGetPosition(row, out _));
        e.Handled = true;
    }

    private async void OnEditApp(object? sender, RoutedEventArgs e) { if (ItemOf<AppButtonViewModel>(sender) is { } app) await ViewModel.EditApp(app); }
    private async void OnRemoveApp(object? sender, RoutedEventArgs e) { if (ItemOf<AppButtonViewModel>(sender) is { } app) await ViewModel.RemoveApp(app); }
}
