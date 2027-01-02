using Autofac;
using Avalonia.VisualTree;
using Avalonia.Input;
using Avalonia.Input.Platform;
using Avalonia;
using Avalonia.Automation;
using Avalonia.Controls;
using Avalonia.Data.Converters;
using Avalonia.Interactivity;
using Avalonia.Platform.Storage;
using Avalonia.Threading;
using Sidecar.App.Controls;
using Sidecar.App.Services;
using Sidecar.App.ViewModels.Lists;
using Sidecar.App.ViewModels.Notes;
using Sidecar.App.ViewModels.Settings;
using Sidecar.App.ViewModels;
using Sidecar.App.Views.Search;
using Sidecar.App.Views.Settings;
using Sidecar.Core.Config;
using Sidecar.Core.Lists.Goals;
using Sidecar.Core.Lists.Lookups;
using Sidecar.Core.Lists;
using Sidecar.Core.Reference;

namespace Sidecar.App.Views;

public partial class MainWindow : Window
{
    /// <summary>Shows a game by its display name in the picker.</summary>
    public static readonly IValueConverter GameName =
        new FuncValueConverter<object?, string>(o => o is GameEntry g ? g.DisplayName : "");

    public static readonly IValueConverter AsGame = new FuncValueConverter<object?, GameEntry?>(o => o as GameEntry);

    /// <summary>What the minimize, maximize and close buttons take up, at the right end of the top bar.</summary>
    public const double WindowButtonsWidth = 140;

    /// <summary>The most of the window's height the panel above the notes takes.</summary>
    private const double TrackerShare = 0.58;

    private readonly string? layoutPath;
    private WindowLayout layout;
    private double drawnNotesWidth;
    private bool sideAtHome;   // home has the window to itself unless asked, whatever pages and lists do
    private readonly DispatcherTimer saveTimer = new() { Interval = TimeSpan.FromSeconds(20) };

    /// <summary>The window's own scope, which builds its view model and the settings window's.</summary>
    private readonly ILifetimeScope? scope;

    public MainWindow() : this(null) { }

    /// <param name="app">What the whole app shares; the window begins its own scope in it. None leaves the window empty, as in the designer.</param>
    public MainWindow(string? layoutPath, ILifetimeScope? app = null)
    {
        this.layoutPath = layoutPath;
        layout = layoutPath is null ? new WindowLayout() : WindowLayout.Load(layoutPath);
        InitializeComponent();
        PageList.AddHandler(KeyDownEvent, OnPageKey, RoutingStrategies.Tunnel);   // the list itself swallows Enter
        AddHandler(KeyDownEvent, OnKey, RoutingStrategies.Tunnel);
        Host.SearchWanted += OpenSearch;
        Host.SearchChosen += answer => _ = ViewModel.Lists.UseSearch(answer);
        Host.PictureWanted = address => ViewModel.Reference.PictureWanted(address);
        Host.PictureTaken += () => ViewModel.Reference.ShowPictures();
        if (BrowserEngine.Shared is { } engine)
        {
            engine.ExtensionPageWanted += OnExtensionPageWanted;
            Closed += (_, _) => engine.ExtensionPageWanted -= OnExtensionPageWanted;
        }
        Width = layout.Width;
        Height = layout.Height;
        if (layout.PlaceOn(Screens.All.Select(s => (s.WorkingArea.X, s.WorkingArea.Y, s.WorkingArea.Width, s.WorkingArea.Height))) is { } place)
        {
            WindowStartupLocation = WindowStartupLocation.Manual;
            Position = new PixelPoint(place.X, place.Y);
        }
        if (layout.Maximized) WindowState = WindowState.Maximized;   // on the monitor it was placed on
        ApplyLayout();

        SizeChanged += (_, _) => { ApplyLayout(); RememberWindow(); };
        PositionChanged += (_, _) => RememberWindow();
        PropertyChanged += (_, e) => { if (e.Property == WindowStateProperty) RememberWindow(); };
        Closing += (_, _) =>
        {
            ViewModel.Notes.Dispose();
            ViewModel.Lists.Dispose();
            ViewModel.Reference.Flush();
            saveTimer.Stop();
            SaveLayout();
            ViewModel.Updates?.InstallOnClose();   // last, so Velopack's wait for the exit starts as late as it can
        };
        Closed += (_, _) => scope?.Dispose();
        // Looked for once the window is up, so a slow network never holds up the start.
        Opened += (_, _) => _ = StartQuietWorkAsync();
        // It can have been open since the last time, so "today" and what counts as last time may have moved on.
        Activated += (_, _) => { if (DataContext is MainViewModel { ShowsHome: true } vm) vm.Home.Refresh(); };
        DataContextChanged += (_, _) =>
        {
            if (DataContext is not MainViewModel vm) return;
            if (vm.Updates is { } updates) updates.CloseWanted += Close;
            vm.ExtensionPopupWanted += ShowExtensionPopup;
            vm.Lists.PropertyChanged += (_, e) => { if (e.PropertyName == nameof(ListsViewModel.HasPanel)) ApplyLayout(); };
            vm.Notes.PropertyChanged += (_, e) => { if (e.PropertyName == nameof(NotesViewModel.HasGame)) ApplyLayout(); };
            vm.PropertyChanged += (_, e) =>
            {
                if (e.PropertyName != nameof(MainViewModel.ShowsHome) || vm.ShowsHome == wasHome) return;
                wasHome = vm.ShowsHome;
                sideAtHome = false;
                ApplyLayout();
            };
            vm.PropertyChanged += (_, e) =>
            {
                if (e.PropertyName is nameof(MainViewModel.ShowsHome) or nameof(MainViewModel.StatusMessage) or nameof(MainViewModel.GameProblems)) ArrangeBar();
            };
            HomePart.Scrolled += ArrangeBar;
            vm.SideWanted += () =>
            {
                if (vm.ShowsHome) sideAtHome = true; else layout = layout with { NotesOpen = true };
                ApplyLayout();
            };
            // Sessions are saved as they go: a crash shouldn't lose when the game was last played.
            vm.Plays.Changed += now => { if (now) SaveLayout(); else if (!saveTimer.IsEnabled) saveTimer.Start(); };
            saveTimer.Tick += (_, _) => { saveTimer.Stop(); SaveLayout(); };
            wasHome = vm.ShowsHome;
            ApplyLayout();
            ArrangeBar();
        };
        if (app is null) return;
        scope = SidecarParts.BeginWindow(app, this);
        DataContext = scope.Resolve<MainViewModel>();
    }

    private bool wasHome;
    private MainViewModel ViewModel => (MainViewModel)DataContext!;
    private bool SideOpen => (DataContext as MainViewModel)?.ShowsHome == true ? sideAtHome : layout.NotesOpen;

    /// <summary>Home's picture runs on behind the top bar, unless a message sits between them.</summary>
    private void ArrangeBar()
    {
        var behind = ViewModel is { ShowsHome: true, StatusMessage: null, GameProblems: null };
        HomePart.Margin = new Thickness(0, behind ? -PageBar.Height : 0, 0, 0);
        PageBar.Classes.Set("clear", behind && HomePart.IsAtTop);
        PageBar.Classes.Set("solid", behind && !HomePart.IsAtTop);
    }

    private ColumnDefinition NotesColumn => Columns.ColumnDefinitions[3];

    /// <summary>Opens or closes the side columns. The notes also stay away until there's a game to keep notes for.</summary>
    private void ApplyLayout()
    {
        KeepNotesWidth();
        var notes = SideOpen && (DataContext as MainViewModel)?.Notes.HasGame == true;
        Columns.ColumnDefinitions[0].Width = new GridLength(layout.SidebarOpen ? WindowLayout.SidebarWidth : 0);
        Columns.ColumnDefinitions[1].MinWidth = WindowLayout.MinPageWidth;
        Columns.ColumnDefinitions[2].Width = new GridLength(notes ? WindowLayout.SplitterWidth : 0);
        NotesColumn.MinWidth = notes ? WindowLayout.MinNotesWidth : 0;
        drawnNotesWidth = notes ? layout.NotesWidthIn(IsVisible ? ClientSize.Width : layout.Width) : 0;
        NotesColumn.Width = new GridLength(drawnNotesWidth);
        Sidebar.IsVisible = layout.SidebarOpen;
        NoticeBelow.IsVisible = !layout.SidebarOpen;
        GameTitle.IsVisible = !layout.SidebarOpen;
        NotesSplitter.IsVisible = NotesSide.IsVisible = notes;
        // Whichever bar is rightmost leaves room for the window's own buttons.
        PageBar.Padding = new Thickness(6, 0, notes ? 6 : WindowButtonsWidth, 0);
        var tracker = (DataContext as MainViewModel)?.Lists.HasPanel == true;
        Tracker.IsVisible = tracker;
        Tracker.MaxHeight = (IsVisible ? ClientSize.Height : layout.Height) * TrackerShare;
        Tracker.HeaderRoom = WindowButtonsWidth;
        NotesPart.HeaderRoom = tracker ? 6 : WindowButtonsWidth;
        Label(SidebarToggle, layout.SidebarOpen ? "Hide sidebar" : "Show sidebar");
        var side = tracker ? "notes and what's still needed" : "notes";
        Label(NotesToggle, SideOpen ? $"Hide {side}" : $"Show {side}");
        NotesToggleText.Text = tracker ? "Notes and needs" : "Notes";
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
    /// Notes the place, size and state to come back to. Posted, because while maximizing, the new size can
    /// arrive before the new state, and the maximized size isn't the one to keep.
    /// </summary>
    private void RememberWindow() => Dispatcher.UIThread.Post(() =>
    {
        if (!IsVisible) return;
        if (WindowState == WindowState.Normal) layout = layout with { Width = ClientSize.Width, Height = ClientSize.Height, X = Position.X, Y = Position.Y };
        if (WindowState != WindowState.Minimized) layout = layout with { Maximized = WindowState == WindowState.Maximized };
    });

    private void SaveLayout()
    {
        if (layoutPath is null) return;
        KeepNotesWidth();
        layout = layout with { Playthroughs = ViewModel.Lists.Chosen, Sessions = ViewModel.Plays.Records, Sections = ViewModel.Reference.SectionsOf, NoLookup = ViewModel.Lists.NoLookup.ToList() };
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
        if (ViewModel.ShowsHome) sideAtHome = !sideAtHome; else layout = layout with { NotesOpen = !layout.NotesOpen };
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
        ViewModel.Lists.Detach();
        ViewModel.Reference.Flush();
        var configBefore = ViewModel.ConfigFolder;
        var window = new SettingsWindow();
        using var settingsScope = SidecarParts.BeginDialogWindow(scope!, window);
        var settings = settingsScope.Resolve<Func<string?, SettingsViewModel>>()(current);
        window.DataContext = settings;
        await window.ShowDialog(this);
        ViewModel.FollowSettings(settings, configBefore);
        ViewModel.Reload(selectFolder: settings.FinalFolder(current ?? settings.AddedFolder), launchAutostart: false);
        SaveLayout();
    }

    /// <summary>Keys that work wherever the focus is in this window. Web pages and the notes keep theirs; pages pass Ctrl+K on.</summary>
    private void OnKey(object? sender, KeyEventArgs e)
    {
        var typing = FocusManager?.GetFocusedElement() is TextBox;
        if (e is { Key: Key.K, KeyModifiers: KeyModifiers.Control }) OpenSearch();
        else if (e is { Key: Key.V, KeyModifiers: KeyModifiers.Control } && ViewModel.Reference is { IsOpen: true, ShowsCards: true } && !typing) _ = ReferencePart.Paste();
        else if (e is { Key: Key.Escape, KeyModifiers: KeyModifiers.None } && ViewModel.Reference is { IsOpen: true, ShowsCards: false } && !typing) ViewModel.Reference.CloseItem();
        else if (e is { Key: Key.Z, KeyModifiers: KeyModifiers.Control } && !typing) ViewModel.Notices.Undo();
        else return;
        e.Handled = true;
    }

    private SearchWindow? search;

    private void OnSearch(object? sender, RoutedEventArgs e) => OpenSearch();

    private void OpenSearch()
    {
        if (search is not null || !ViewModel.HasGames || OwnedWindows.Count > 0) return;
        search = new SearchWindow { DataContext = ViewModel.NewSearch() };
        search.Closed += (_, _) => search = null;
        search.ShowOver(this);
    }

    /// <summary>Keeps where the page is now, which can be somewhere else than where it started.</summary>
    private async void OnKeepPage(object? sender, RoutedEventArgs e)
    {
        if (ViewModel.SelectedPage is not { Check: { } check } page) return;
        await Host.RefreshState();
        if (page.Check == check) check.Keep(page.Current.AbsoluteUri);
    }

    private async void OnAddToReference(object? sender, RoutedEventArgs e)
    {
        if (ViewModel.SelectedPage is not { } page) return;
        await Host.RefreshState();
        var title = await Host.PageTitle() ?? page.Title;
        var highlighted = await Host.Highlighted();
        if (ViewModel.SelectedPage != page) return;
        await ViewModel.Reference.Add([new PasteChoice(ReferenceKind.Page, "", [], page.Current.AbsoluteUri)], LinkLabel.Short(title, ViewModel.SelectedGame?.DisplayName ?? ""), highlighted: highlighted);
    }

    private void OnCloseLinked(object? sender, RoutedEventArgs e) => ViewModel.CloseLinked();

    private static T? ItemOf<T>(object? sender) where T : class => (sender as Control)?.DataContext as T;

    /// <summary>A click on the page that's already selected changes no selection, but still means: show it.</summary>
    private void OnPageTapped(object? sender, TappedEventArgs e)
    {
        if (!PageListBox.IsOnButton(e) && (e.Source as Visual)?.FindAncestorOfType<ListBoxItem>(includeSelf: true) is { DataContext: PageViewModel page }) ViewModel.OpenPage(page);
    }

    private void OnPageKey(object? sender, KeyEventArgs e)
    {
        if (e.Key != Key.Enter || PageListBox.IsOnButton(e) || ViewModel.ShowsPage || ViewModel.SelectedPage is null) return;
        ViewModel.ShowPage();
        e.Handled = true;
    }

    /// <summary>Offers every place the open page can go: a new entry, an entry that's there, or one of its needs.</summary>
    private async void OnAddToList(object? sender, RoutedEventArgs e)
    {
        if (ViewModel.SelectedPage is not { } page) return;
        await Host.RefreshState();
        var link = new ListLink(await Host.PageTitle() ?? page.Title, page.Current.AbsoluteUri);
        if (ViewModel.SelectedPage != page) return;
        var lists = ViewModel.Lists;
        var items = new List<Control>();
        foreach (var list in lists.Playthrough.Lists.Select(l => l.Definition).Where(l => l.Readable))
        {
            var menu = Menus.Submenu(list.Name);
            menu.Items.Add(Menus.Item("New entry", () => lists.AddGoal(list, link)));
            var open = lists.Playthrough.UnfinishedGoals.Where(g => ReferenceEquals(g.List.Definition, list)).OrderBy(g => g.Place).ThenBy(g => g.Definition.Title, StringComparer.CurrentCultureIgnoreCase).Select(g => g.Definition).ToList();
            if (open.Count > 0) menu.Items.Add(new Separator());
            foreach (var entry in open)
            {
                if (entry.Needs.Count == 0)
                {
                    menu.Items.Add(Menus.Item($"Attach to {entry.Title}", () => lists.Attach(list, entry.Title, null, link)));
                    continue;
                }
                var inside = Menus.Submenu($"Attach to {entry.Title}");
                inside.Items.Add(Menus.Item("The entry itself", () => lists.Attach(list, entry.Title, null, link)));
                inside.Items.Add(new Separator());
                foreach (var need in Names.InOrder(entry.Needs, n => n.Name)) inside.Items.Add(Menus.Item(need.Name, () => lists.Attach(list, entry.Title, need.Name, link)));
                menu.Items.Add(inside);
            }
            items.Add(menu);
        }
        if (items.Count > 0) items.Add(new Separator());
        items.Add(Menus.Item("New list...", () => _ = lists.NewListWith(link)));
        Menus.Show(AddToList, items);
    }

    /// <summary>The menu belongs to the whole row, so the keyboard's menu key finds it too.</summary>
    private void OnPageMenu(object? sender, ContextRequestedEventArgs e)
    {
        if ((e.Source as Visual)?.FindAncestorOfType<ListBoxItem>(includeSelf: true) is not { DataContext: PageViewModel page } row) return;
        var items = new List<Control> { Menus.Item("Open", () => ViewModel.OpenPage(page)), Menus.Item("Add to what's open", () => ViewModel.AddToPanes(page)) };
        if (!page.IsCard) items.AddRange(AddressItems(page));
        items.Add(new Separator());
        if (page.IsLinked)
        {
            items.Add(Menus.Item("Keep it in the sidebar...", () => _ = ViewModel.KeepLinked(page)));
            items.Add(Menus.Item("Close", ViewModel.CloseLinked));
        }
        else
        {
            items.Add(page.CardId is { } id ? Menus.Item("Open its card", () => ViewModel.Reference.OpenCard(id)) : Menus.Item("Move to Reference", () => ViewModel.Reference.TakeFromSidebar(page.Config!)));
            items.Add(Menus.Item("Edit...", () => _ = ViewModel.EditPage(page)));
            items.Add(Menus.Item("Remove...", () => _ = ViewModel.RemovePage(page)));
        }
        Menus.Show(row, e, items);
    }

    /// <summary>For where a page is now.</summary>
    private IEnumerable<Control> AddressItems(PageViewModel page)
    {
        yield return Menus.Item("Open in your browser", () => ViewModel.Lists.OpenInBrowser(page.Current.AbsoluteUri));
        yield return Menus.Item("Copy link", () => ViewModel.Lists.CopyAddress(page.Current.AbsoluteUri));
    }

    private void OnAddressMenu(object? sender, ContextRequestedEventArgs e)
    {
        if (ViewModel.SelectedPage is { } page) Menus.Show((Control)sender!, e, AddressItems(page));
    }

    private void OnListMenu(object? sender, ContextRequestedEventArgs e)
    {
        if (ItemOf<ListItemViewModel>(sender) is not { } row) return;
        var list = new ListScreenViewModel(ViewModel.Lists, row.List);
        List<Control> items =
        [
            Menus.Item("Open", () => row.OpenCommand.Execute(null)), new Separator(),
            Menus.Item("Rename...", () => list.RenameCommand.Execute(null)),
        ];
        if (list.CanMakeOwn) items.Add(Menus.Item(list.MakeOwnText, () => list.MakeOwnCommand.Execute(null)));
        if (list.CanMakeShared) items.Add(Menus.Item("Use it in every playthrough", () => list.MakeSharedCommand.Execute(null)));
        items.Add(Menus.Item("Delete...", () => list.DeleteCommand.Execute(null)));
        Menus.Show((Control)sender!, e, items);
    }

    private void OnAppFolder(object? sender, RoutedEventArgs e)
    {
        if (ItemOf<AppButtonViewModel>(sender) is not { } app) return;
        if (Path.GetDirectoryName(Environment.ExpandEnvironmentVariables(app.App.Path)) is { Length: > 0 } folder && Directory.Exists(folder)) _ = Launcher.LaunchDirectoryInfoAsync(new DirectoryInfo(folder));
        else ViewModel.StatusMessage = $"The folder of {app.Name} isn't there.";
    }

    private async void OnEditApp(object? sender, RoutedEventArgs e) { if (ItemOf<AppButtonViewModel>(sender) is { } app) await ViewModel.EditApp(app); }
    private async void OnRemoveApp(object? sender, RoutedEventArgs e) { if (ItemOf<AppButtonViewModel>(sender) is { } app) await ViewModel.RemoveApp(app); }

    private void OnExtensionPageWanted(Uri address) => (DataContext as MainViewModel)?.ShowExtensionPage(address);

    /// <summary>Opens an extension's popup below the extensions button, as a browser does.</summary>
    private void ShowExtensionPopup(ExtensionPage popup)
    {
        ExtensionsButton.Flyout?.Hide();
        new ExtensionPopupWindow(popup, ViewModel.ShowExtensionPage).ShowBelow(ExtensionsButton, this);
    }

    // Closed after the button's command has run: closing it first takes the button out of the window, and its command with it.
    private void OnExtensionsMenuClick(object? sender, RoutedEventArgs e) => Dispatcher.UIThread.Post(() => ExtensionsButton.Flyout?.Hide());

    /// <summary>Starts the extensions, then checks for Sidecar's updates and, when they're set to update, theirs, without stopping the window.</summary>
    private async Task StartQuietWorkAsync()
    {
        if (DataContext is not MainViewModel viewModel) return;
        var engine = BrowserEngine.Shared;
        try
        {
            if (viewModel.Extensions is { } extensions)
            {
                var profile = engine is null ? null : await engine.AttachAsync(this);
                await extensions.StartAsync(profile, engine?.Problem);
            }
        }
        finally
        {
            engine?.MarkStarted();
        }
        if (viewModel.Updates is { } updates) await updates.CheckQuietlyAsync();
        if (viewModel.Extensions is { UpdatesAtStartup: true } toUpdate) await toUpdate.UpdateAllAsync();
    }
}
