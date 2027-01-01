using Avalonia;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Interactivity;
using Avalonia.Threading;
using Avalonia.VisualTree;
using Sidecar.App.Services;
using Sidecar.App.ViewModels.Notes;
using Sidecar.App.ViewModels.Reference;

namespace Sidecar.App.Views.Reference;

/// <summary>One opened reference item.</summary>
public partial class ReferenceItemView : UserControl
{
    private const double RoomForAll = 640, RoomForWords = 560, RoomForTools = 500, PaneMargin = 4;

    /// <summary>The header's name: a pane is dragged by it.</summary>
    public const string HeaderName = "Header";

    /// <summary>The compact bar a pane has for a header while several are open, dragged by too.</summary>
    public const string PaneBarName = "PaneBar";

    private TableViewModel? table;
    private ReferenceItemViewModel? shown;

    public ReferenceItemView()
    {
        InitializeComponent();
        SizeChanged += (_, _) =>
        {
            // The title comes first. What goes is in the menu or the edit form too.
            GroupList.IsVisible = TagList.IsVisible = SourceText.IsVisible = Bounds.Width >= RoomForAll;
            Tools.IsVisible = Bounds.Width >= RoomForTools;
            WordButtons.IsVisible = Bounds.Width >= RoomForWords;   // they're in the menu too
            PlacePage();
        };
        Reading.LinkOpened += url => Item?.OpenLink(url);
        Editor.AddressOpened += url => Item?.OpenLink(url.AbsoluteUri);
        Editor.Changed += (typed, id) => Item?.OnEditorChanged(typed, id);
        Editor.Emptied += () => Item?.ResendToEditor();
        Editor.PicturePasted += (data, id) => { if (Item?.PastePicture(data, id) is { } markdown) Editor.Insert(markdown, id); };
        TableRows.AddHandler(KeyDownEvent, OnCellKey, RoutingStrategies.Tunnel);   // before the text box takes Enter and the list the arrows
        Typing.PropertyChanged += (_, e) => { if (e.Property == IsVisibleProperty && Typing.IsVisible) Dispatcher.UIThread.Post(() => Typing.Focus()); };
        DataContextChanged += (_, _) =>
        {
            ShowInEditor(Item);
            if (table is not null) table.RowWanted -= ShowRow;
            table = Item?.Table;
            if (table is null) return;
            table.RowWanted += ShowRow;
            if (table.Selected is { } row) ShowRow(row, false);   // asked for before this view was there
        };
    }

    private ReferenceItemViewModel? Item => DataContext as ReferenceItemViewModel;

    private ReferenceViewModel? reference;   // watched while this is on screen, for whether several are open

    protected override void OnAttachedToVisualTree(VisualTreeAttachmentEventArgs e)
    {
        base.OnAttachedToVisualTree(e);
        reference = Item?.Reference;
        if (reference is not null) reference.PropertyChanged += OnReferenceChanged;
        PlacePage();
    }

    protected override void OnDetachedFromVisualTree(VisualTreeAttachmentEventArgs e)
    {
        base.OnDetachedFromVisualTree(e);
        if (reference is not null) reference.PropertyChanged -= OnReferenceChanged;
        reference = null;
    }

    private void OnReferenceChanged(object? sender, System.ComponentModel.PropertyChangedEventArgs e)
    {
        if (e.PropertyName == nameof(ReferenceViewModel.HasSeveral)) PlacePage();
    }

    /// <summary>Among several panes, what's shown goes almost to the edges, so a zoomed picture loses little at its sides.</summary>
    private void PlacePage()
    {
        if (Item?.Reference.HasSeveral == true) Page.Margin = new Thickness(PaneMargin);
        else if (Bounds.Width >= RoomForTools) Page.Margin = new Thickness(24, 14, 24, 16);
        else Page.Margin = new Thickness(12, 10, 12, 12);   // a narrow window
    }

    /// <summary>The editor follows the item that's open; this view is used again for the next one.</summary>
    private void ShowInEditor(ReferenceItemViewModel? item)
    {
        if (shown is not null)
        {
            shown.EditorLoadRequested -= LoadEditor;
            shown.PropertyChanged -= OnItemChanged;
        }
        shown = item;
        if (item is null) return;
        item.EditorLoadRequested += LoadEditor;
        item.PropertyChanged += OnItemChanged;
        item.ResendToEditor();
        if (item.Line is { } line) Editor.GoToLine(line);
    }

    private void LoadEditor(string text, EditorLoad how, int id) => Editor.Load(text, how, id, shown?.TextFolder);

    private void OnItemChanged(object? sender, System.ComponentModel.PropertyChangedEventArgs e)
    {
        if (e.PropertyName == nameof(ReferenceItemViewModel.Line) && shown?.Line is { } line) Editor.GoToLine(line);
    }

    private void ShowRow(TableRowViewModel row, bool type) => Dispatcher.UIThread.Post(() =>
    {
        TableRows.ScrollIntoView(row);
        if (type) Dispatcher.UIThread.Post(() => TableRows.ContainerFromItem(row)?.FindDescendantOfType<TextBox>()?.Focus(), DispatcherPriority.Background);
    }, DispatcherPriority.Loaded);

    private void OnCellLeft(object? sender, RoutedEventArgs e) => ((sender as Control)?.DataContext as TableCellViewModel)?.Commit();

    private void OnCellKey(object? sender, KeyEventArgs e)
    {
        if (e.Source is not Control { DataContext: TableCellViewModel cell }) return;
        if (e.Key == Key.Enter && e.KeyModifiers == KeyModifiers.None) cell.Commit();
        else if (e.Key == Key.Escape) cell.Cancel();
        else return;
        TableRows.Focus();
        e.Handled = true;
    }

    private void OnReattach(object? sender, RoutedEventArgs e)
    {
        if (Item is not { } item || sender is not Button button) return;
        var files = item.Candidates.Select(f => Menus.Item(f, () => item.Reattach(f))).ToList();
        Menus.Show(button, files.Count > 0 ? files : [new MenuItem { Header = "Every file in the folder belongs to an item", IsEnabled = false }]);
    }

    private async void OnReplaceByPaste(object? sender, RoutedEventArgs e)
    {
        if (Item is not { } item || TopLevel.GetTopLevel(this)?.Clipboard is not { } clipboard) return;
        try { item.ReplaceWith(await Copied.ReadClipboard(clipboard)); }
        catch (Exception error) { item.Report($"Couldn't paste it: {error.Message}"); }   // another program can hold the clipboard
    }
}
