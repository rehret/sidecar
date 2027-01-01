using Avalonia;
using Avalonia.Controls;
using Avalonia.Interactivity;
using Sidecar.App.Services;
using Sidecar.App.ViewModels.Reference;

namespace Sidecar.App.Views.Reference;

/// <summary>A game's reference material, in the center of the main window.</summary>
public partial class ReferenceScreen : UserControl
{
    private const double CardWidth = 300, Roomy = 860, RoomForHint = 640, LineRoom = 60;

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
