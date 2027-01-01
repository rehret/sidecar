using System.Collections.Specialized;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.Templates;
using Avalonia.Interactivity;
using Sidecar.App.Services;
using Sidecar.App.ViewModels.Reference;

namespace Sidecar.App.Views.Reference;

/// <summary>A game's reference material, in the center of the main window.</summary>
public partial class ReferenceScreen : UserControl
{
    private const double CardWidth = 300, Roomy = 860, RoomForHint = 640, LineRoom = 60;

    private readonly Dictionary<ReferenceItemViewModel, ContentControl> besideViews = [];   // kept while open, so a picture keeps its zoom
    private ReferenceViewModel? watched;

    public static readonly StyledProperty<int> CardColumnsProperty = AvaloniaProperty.Register<ReferenceScreen, int>(nameof(CardColumns), 3);
    /// <summary>How many cards go beside each other.</summary>
    public int CardColumns { get => GetValue(CardColumnsProperty); set => SetValue(CardColumnsProperty, value); }

    public ReferenceScreen()
    {
        InitializeComponent();
        SizeChanged += (_, _) =>
        {
            var side = Bounds.Width >= Roomy ? 48 : 24;
            Body.Margin = new Thickness(side, 28, side, 32);
            CardColumns = Math.Max(1, (int)((Bounds.Width - 2 * side) / CardWidth));
            PasteHint.IsVisible = Bounds.Width >= RoomForHint;
        };
        // The line between the two kinds of filter only makes sense while they're on one row.
        LayoutUpdated += (_, _) => ChipLine.IsVisible = Reference is { GroupChips.Count: > 0, KindChips.Count: > 0 }
            && GroupList.DesiredSize.Width + KindList.DesiredSize.Width + LineRoom <= Bounds.Width - Body.Margin.Left - Body.Margin.Right;
        DataContextChanged += (_, _) => Watch(Reference);
    }

    private void Watch(ReferenceViewModel? reference)
    {
        if (watched is not null)
        {
            watched.Beside.CollectionChanged -= OnBesideChanged;
            watched.PropertyChanged -= OnReferenceChanged;
        }
        watched = reference;
        if (reference is not null)
        {
            reference.Beside.CollectionChanged += OnBesideChanged;
            reference.PropertyChanged += OnReferenceChanged;
        }
        LayOutBeside();
    }

    private void OnBesideChanged(object? sender, NotifyCollectionChangedEventArgs e) => LayOutBeside();

    private void OnReferenceChanged(object? sender, System.ComponentModel.PropertyChangedEventArgs e)
    {
        if (e.PropertyName == nameof(ReferenceViewModel.IsStacked)) LayOutBeside();
    }

    /// <summary>
    /// A place for what's open and one for each item beside it, evenly sized, with a divider to drag between each two:
    /// columns side by side, or rows when they're stacked.
    /// </summary>
    private void LayOutBeside()
    {
        var beside = watched?.Beside.ToList() ?? [];
        var stacked = watched?.IsStacked == true;
        foreach (var gone in besideViews.Keys.Except(beside).ToList()) besideViews.Remove(gone);
        var main = OpenItems.Children[0];
        OpenItems.Children.Clear();
        OpenItems.ColumnDefinitions.Clear();
        OpenItems.RowDefinitions.Clear();
        var places = 0;
        void AddPlace(Control control, GridLength size, double least)
        {
            if (stacked) OpenItems.RowDefinitions.Add(new RowDefinition(size) { MinHeight = least });
            else OpenItems.ColumnDefinitions.Add(new ColumnDefinition(size) { MinWidth = least });
            Grid.SetRow(control, stacked ? places : 0);
            Grid.SetColumn(control, stacked ? 0 : places);
            OpenItems.Children.Add(control);
            places++;
        }
        AddPlace(main, GridLength.Star, stacked ? LeastHeight : LeastWidth);
        foreach (var item in beside)
        {
            var divider = new GridSplitter
            {
                ResizeDirection = stacked ? GridResizeDirection.Rows : GridResizeDirection.Columns,
                Background = this.FindResource("FrameBrush") as Avalonia.Media.IBrush,
            };
            AddPlace(divider, new GridLength(5), 0);
            AddPlace(ViewOf(item), GridLength.Star, stacked ? LeastHeight : LeastWidth);
        }
        if (OpenItems.ColumnDefinitions.Count == 0) OpenItems.ColumnDefinitions.Add(new ColumnDefinition(GridLength.Star));
        if (OpenItems.RowDefinitions.Count == 0) OpenItems.RowDefinitions.Add(new RowDefinition(GridLength.Star));
    }

    private const double LeastWidth = 240, LeastHeight = 160;

    private ContentControl ViewOf(ReferenceItemViewModel item)
    {
        if (besideViews.TryGetValue(item, out var known)) return known;
        var view = new ContentControl
        {
            Content = item,
            ContentTemplate = (IDataTemplate)Resources["OpenItem"]!,
            HorizontalContentAlignment = Avalonia.Layout.HorizontalAlignment.Stretch,
            VerticalContentAlignment = Avalonia.Layout.VerticalAlignment.Stretch,
        };
        besideViews[item] = view;
        return view;
    }

    private ReferenceViewModel? Reference => DataContext as ReferenceViewModel;

    private void Section(SectionsBy by) { if (Reference is { } reference) reference.By = by; }
    private void OnByGroup(object? sender, RoutedEventArgs e) => Section(SectionsBy.Group);
    private void OnByKind(object? sender, RoutedEventArgs e) => Section(SectionsBy.Kind);
    private void OnByNone(object? sender, RoutedEventArgs e) => Section(SectionsBy.None);

    private void OnPaste(object? sender, RoutedEventArgs e) => _ = Paste();

    /// <summary>Adds whatever was copied.</summary>
    public async Task Paste()
    {
        if (Reference is not { IsReadable: true } reference || TopLevel.GetTopLevel(this)?.Clipboard is not { } clipboard) return;
        try
        {
            var copied = await Copied.ReadClipboard(clipboard);
            foreach (var file in copied.Files) await reference.AddFile(file);
            if (copied.Choices.Count > 0) await reference.Add(copied.Choices);
            else if (copied.Files.Count == 0) reference.Report("There's nothing on the clipboard that can be added. Copy a picture, a table, some text or a web address first.");
        }
        catch (Exception e) { reference.Report($"Couldn't paste it: {e.Message}"); }   // another program can hold the clipboard
    }
}
