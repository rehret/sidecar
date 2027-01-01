using Autofac;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Headless;
using Avalonia.Headless.XUnit;
using Avalonia.Input;
using Avalonia.VisualTree;
using Sidecar.App.ViewModels;
using Sidecar.App.ViewModels.Reference;
using Sidecar.App.Views.Reference;
using Sidecar.Core.Config;

namespace Sidecar.App.UiTests;

/// <summary>Reference items open as panes in a real window, and are moved by dragging a header onto another pane's edge.</summary>
public sealed class SideBySideTests : IDisposable
{
    private readonly string folder = Directory.CreateTempSubdirectory("sidecar-panes").FullName;

    public void Dispose() => Directory.Delete(folder, true);

    private static string Describe(PaneNode<ReferenceItemViewModel>? node) => node switch
    {
        ItemPane<ReferenceItemViewModel> pane => pane.Item.Name,
        PaneSplit<ReferenceItemViewModel> split => "[" + string.Join(split.Direction == SplitDirection.Columns ? " | " : " / ", split.Children.Select(Describe)) + "]",
        _ => "",
    };

    private static string? AutomationName(Control control) => Avalonia.Automation.AutomationProperties.GetName(control);

    /// <summary>Lays the window out and draws a frame, so the pointer finds what's under it.</summary>
    private static void Draw(Window window)
    {
        window.UpdateLayout();
        AvaloniaHeadlessPlatform.ForceRenderTimerTick();
        Avalonia.Threading.Dispatcher.UIThread.RunJobs();
    }

    [AvaloniaFact]
    public async Task Panes_are_laid_out_as_the_tree_says_and_a_header_dragged_onto_an_edge_moves_its_pane()
    {
        var game = Path.Combine(folder, "games", "destiny-2");
        Directory.CreateDirectory(game);
        File.WriteAllText(Path.Combine(game, "game.yaml"), "name: Destiny 2\n");
        File.WriteAllText(Path.Combine(game, "reference.yaml"), "items:\n  - title: Symbols\n    url: https://x.example/symbols\n  - title: First encounter\n    url: https://x.example/first\n  - title: Second encounter\n    url: https://x.example/second\n");
        var store = new SettingsStore(Path.Combine(folder, "settings.yaml"));
        store.SaveConfigFolder(folder);
        var builder = new ContainerBuilder();
        SidecarParts.AddWindowParts(builder);
        SidecarParts.AddThisMachine(builder, store, new WindowLayout());
        using var app = builder.Build();
        var window = new Window { Width = 1500, Height = 900 };
        using var parts = SidecarParts.BeginWindow(app, window);
        var main = parts.Resolve<MainViewModel>();
        var reference = main.Reference;
        reference.Show(GameLibrary.LoadGame(game));
        await reference.Reading;
        var screen = new ReferenceScreen { DataContext = reference };
        window.Content = screen;
        window.Show();
        var panes = screen.FindControl<PaneLayoutView>("OpenItems")!;
        var byName = reference.Cards.ToDictionary(c => c.Name, c => c.Item);
        ReferenceItemViewModel Item(string name) => reference.Panes.Panes.Single(p => p.Item.Name == name).Item;
        Border PaneView(string name) => panes.GetVisualDescendants().OfType<Border>().Single(b => b.Child is DockPanel inside && inside.Children.OfType<ContentControl>().Any(c => c.Content == Item(name)));
        Point Middle(Visual view, double x, double y) => view.TranslatePoint(new Point(view.Bounds.Width * x, view.Bounds.Height * y), window)!.Value;

        reference.OpenOwnPage(byName["Symbols"]);
        reference.OpenBeside(byName["First encounter"]);
        reference.OpenBeside(byName["Second encounter"]);
        Draw(window);

        var row = panes.GetVisualDescendants().OfType<Grid>().First(g => g.ColumnDefinitions.Count == 5);
        Assert.Equal(2, row.Children.OfType<GridSplitter>().Count());
        var first = PaneView("First encounter");
        foreach (var divider in row.Children.OfType<GridSplitter>())   // a divider drawn over a pane would hide that pane's border
        {
            var left = ((Control)row.Children.Single(c => Grid.GetColumn(c) == Grid.GetColumn(divider) - 1)).Bounds;
            var right = ((Control)row.Children.Single(c => Grid.GetColumn(c) == Grid.GetColumn(divider) + 1)).Bounds;
            Assert.True(divider.Bounds.Left >= left.Right && divider.Bounds.Right <= right.Left, $"divider {divider.Bounds} overlaps {left} or {right}");
        }
        foreach (var name in new[] { "Symbols", "First encounter", "Second encounter" })
        {
            var pane = PaneView(name);
            var right = pane.TranslatePoint(new Point(pane.Bounds.Width, 0), window)!.Value.X;
            var paneHeader = pane.GetVisualDescendants().OfType<Control>().First(c => c.Name == ReferenceItemView.HeaderName);
            Assert.All(paneHeader.GetVisualDescendants().OfType<Button>().Where(b => b.IsEffectivelyVisible), b => Assert.True(b.TranslatePoint(new Point(b.Bounds.Width, 0), window)!.Value.X <= right + 0.5, $"{AutomationName(b)} runs past {name}"));
        }

        // Each pane has a bar across its top to drag it by, the whole width of the pane.
        var bar = PaneView("Second encounter").GetVisualDescendants().OfType<Control>().Single(c => c.Name == PaneLayoutView.DragBarName);
        Assert.True(bar.IsEffectivelyVisible);
        Assert.True(bar.Bounds.Height >= 24);
        Assert.Equal(PaneView("Second encounter").Bounds.Width - 2, bar.Bounds.Width, 1);   // inside the pane's border
        Assert.NotNull(bar.Cursor);   // the move cursor, anywhere on it
        Assert.NotNull(((Border)bar).Background);   // filled, so a press anywhere on it lands on it
        Assert.NotNull(((Border)PaneView("Symbols").GetVisualDescendants().OfType<Control>().Single(c => c.Name == PaneLayoutView.DragBarName)).Background);   // an inactive one too
        Assert.All(row.Children.OfType<GridSplitter>(), d => Assert.NotNull(d.Background));
        var activeBorder = PaneView("Second encounter").BorderBrush as Avalonia.Media.ISolidColorBrush;   // just opened, so active
        Assert.NotNull(activeBorder);
        Assert.NotEqual(Avalonia.Media.Colors.Transparent, activeBorder.Color);
        Assert.Equal(Avalonia.Media.Colors.Transparent, ((Avalonia.Media.ISolidColorBrush)PaneView("Symbols").BorderBrush!).Color);

        // Drag the second encounter by it, near its end, onto the bottom edge of the symbols.
        var from = Middle(bar, 0.9, 0.5);
        var onto = Middle(PaneView("Symbols"), 0.5, 0.92);
        window.MouseDown(from, MouseButton.Left);
        window.MouseMove(new Point(from.X - 20, from.Y));
        window.MouseMove(onto);
        window.MouseUp(onto, MouseButton.Left);
        Draw(window);

        Assert.Equal("[[Symbols / Second encounter] | First encounter]", Describe(reference.Panes.Root));
        Assert.Same(first, PaneView("First encounter"));   // the same view, so a picture keeps its zoom
        Assert.Contains(panes.GetVisualDescendants().OfType<Grid>(), g => g.RowDefinitions.Count == 3);

        // A drop in the middle of a pane is no target. This drag starts on a header button: the header drags too.
        var button = PaneView("First encounter").GetVisualDescendants().OfType<Button>().Single(b => AutomationName(b) == "Open beside");
        from = Middle(button, 0.5, 0.5);
        onto = Middle(PaneView("Symbols"), 0.5, 0.5);
        window.MouseDown(from, MouseButton.Left);
        window.MouseMove(new Point(from.X - 20, from.Y));
        window.MouseMove(onto);
        window.MouseUp(onto, MouseButton.Left);
        Assert.Equal("[[Symbols / Second encounter] | First encounter]", Describe(reference.Panes.Root));

        // A click in a pane makes it the one things open into.
        var inSymbols = Middle(PaneView("Symbols"), 0.5, 0.7);
        window.MouseDown(inSymbols, MouseButton.Left);
        window.MouseUp(inSymbols, MouseButton.Left);
        Assert.Equal("Symbols", reference.Opened!.Name);

        // A plain click on a header button still clicks it.
        var close = PaneView("First encounter").GetVisualDescendants().OfType<Button>().Single(b => Avalonia.Automation.AutomationProperties.GetName(b) == "Close this one");
        var onClose = Middle(close, 0.5, 0.5);
        window.MouseDown(onClose, MouseButton.Left);
        window.MouseUp(onClose, MouseButton.Left);
        Draw(window);
        Assert.Equal("[Symbols / Second encounter]", Describe(reference.Panes.Root));

        reference.CloseItem();
        Draw(window);
        Assert.False(panes.IsVisible);
        window.Close();
        main.Notes.Dispose();
        main.Lists.Dispose();
    }
}
