using System.ComponentModel;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Input.Platform;
using Avalonia.Interactivity;
using Avalonia.Media;
using Avalonia.Media.Imaging;
using Sidecar.App.Services;
using Sidecar.App.ViewModels;

namespace Sidecar.App.Views;

/// <summary>A game's home, in the center of the main window.</summary>
public partial class HomeView : UserControl
{
    private const double TwoColumns = 860, ButtonsBesideName = 1200, PlainHero = 190, TopBar = 40, WidestPicture = 2560;

    public static readonly StyledProperty<int> GoalColumnsProperty = AvaloniaProperty.Register<HomeView, int>(nameof(GoalColumns), 2);
    /// <summary>How many of the other goals go beside each other: enough room for their names comes first.</summary>
    public int GoalColumns { get => GetValue(GoalColumnsProperty); set => SetValue(GoalColumnsProperty, value); }

    private HomeViewModel? home;
    private Bitmap? picture;
    private (string Path, DateTime Changed)? shown;

    public HomeView()
    {
        InitializeComponent();
        SizeChanged += (_, _) => Arrange();
        Scroll.ScrollChanged += (_, _) => Scrolled?.Invoke();
        DataContextChanged += (_, _) =>
        {
            if (home is not null) home.PropertyChanged -= OnHomeChanged;
            home = (DataContext as MainViewModel)?.Home;
            if (home is not null) home.PropertyChanged += OnHomeChanged;
            Arrange();
        };
    }

    /// <summary>Raised when the page under the window's top bar moved.</summary>
    public event Action? Scrolled;
    public bool IsAtTop => Scroll.Offset.Y < 8;

    private void OnHomeChanged(object? sender, PropertyChangedEventArgs e)
    {
        if (string.IsNullOrEmpty(e.PropertyName)) Arrange();   // a refresh, rather than one property
    }

    private void Arrange()
    {
        if (home is null) return;
        ShowPicture();
        var wide = Bounds.Width >= TwoColumns;
        var side = wide ? 48 : 24;
        Hero.MinHeight = picture is null ? PlainHero : Math.Clamp(Bounds.Height * (home.IsSparse ? 0.44 : 0.3), 230, 620);
        HeroText.Margin = new Thickness(side, TopBar + 4, side, 28);   // buttons that wrap make it taller, never under the top bar
        Body.Margin = new Thickness(side, 4, side, side);
        var beside = Bounds.Width >= ButtonsBesideName;
        DockPanel.SetDock(Go, beside ? Dock.Right : Dock.Bottom);
        Go.Margin = beside ? new Thickness(20, 0, 0, 0) : new Thickness(0, 12, 0, 0);
        Go.MaxWidth = beside ? Bounds.Width * 0.6 : double.PositiveInfinity;
        Go.ItemsAlignment = beside ? WrapPanelItemsAlignment.End : WrapPanelItemsAlignment.Start;
        // In one column, what happened last time comes before the goals.
        Grid.SetColumn(StoryPart, wide ? 1 : 0);
        Grid.SetRow(StoryPart, wide || home.HasLast ? 0 : 1);
        Grid.SetRow(GoalsPart, !wide && home.HasLast ? 1 : 0);
        var goalsWidth = wide ? (Bounds.Width - 2 * side - 24) * 1.75 / 2.75 : Bounds.Width - 2 * side;
        GoalColumns = Math.Clamp((int)(goalsWidth / 290), 1, home.Goals.Count == 3 ? 3 : 2);
        Columns.ColumnSpacing = wide ? 24 : 0;
        Columns.RowSpacing = wide ? 0 : 24;
        Columns.ColumnDefinitions[1].Width = wide ? new GridLength(1, GridUnitType.Star) : new GridLength(0);
    }

    private void ShowPicture()
    {
        (string, DateTime)? wanted = home!.Picture is { } path ? (path, File.GetLastWriteTimeUtc(path)) : null;
        if (wanted == shown) return;
        shown = wanted;
        var old = picture;
        picture = null;
        if (wanted is { } file)
        {
            try
            {
                using var stream = new MemoryStream(File.ReadAllBytes(file.Item1));
                if (ImageSize.Of(stream.ToArray()) is { } size && size.Width * size.Height <= MainViewModel.MostPixels)
                    picture = size.Width > WidestPicture ? Bitmap.DecodeToWidth(stream, (int)WidestPicture) : new Bitmap(stream);
            }
            catch (Exception) { shown = null; }   // half copied or not an image after all: plain for now, and tried again
        }
        PicturePart.Background = picture is null ? null : new ImageBrush(picture) { Stretch = Stretch.UniformToFill };
        old?.Dispose();
        Tint.IsVisible = AddPictureText.IsVisible = picture is null;
        PictureDots.IsVisible = !Tint.IsVisible;
    }

    private void OnPicture(object? sender, RoutedEventArgs e)
    {
        if (DataContext is not MainViewModel { SelectedGame.FolderPath: { } game } main) return;
        List<Control> items = [Menus.Item("Choose a picture...", () => _ = Choose(main, game)), Menus.Item("Paste a picture", () => _ = Paste(main, game))];
        if (main.SteamPicture() is { } steam) items.Add(Menus.Item("Use the one from Steam", () => main.SetPicture(game, () => File.ReadAllBytes(steam))));
        if (home?.Picture is not null) items.Add(Menus.Item("Remove the picture", main.RemovePicture));
        Menus.Show(PictureButton, items);
    }

    private static async Task Choose(MainViewModel main, string game)
    {
        if (main.Dialogs is not null && await main.Dialogs.PickPicture($"A picture for {main.SelectedGame?.DisplayName}") is { } path) main.SetPicture(game, () => File.ReadAllBytes(path));
    }

    private async Task Paste(MainViewModel main, string game)
    {
        try
        {
            if (TopLevel.GetTopLevel(this)?.Clipboard is not { } clipboard) return;
            using var image = await clipboard.TryGetBitmapAsync();
            if (image is null) { main.StatusMessage = "There's no picture on the clipboard. Right-click one in your browser and copy it first."; return; }
            using var data = new MemoryStream();
            image.Save(data);
            main.SetPicture(game, data.ToArray);
        }
        catch (Exception e) { main.StatusMessage = $"Couldn't paste the picture: {e.Message}"; }   // another program can hold the clipboard
    }
}
