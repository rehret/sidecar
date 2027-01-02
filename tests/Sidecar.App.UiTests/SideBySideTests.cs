using Autofac;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Headless;
using Avalonia.Headless.XUnit;
using Avalonia.Input;
using Avalonia.VisualTree;
using Sidecar.App.Controls;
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
    public async Task Panes_are_laid_out_as_the_tree_says_and_a_bar_dragged_onto_an_edge_moves_its_pane()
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
        Border PaneView(string name) => panes.GetVisualDescendants().OfType<Border>().Single(b => b.Child is ReferenceItemView v && v.DataContext == Item(name));
        Control Named(Visual within, string name) => within.GetVisualDescendants().OfType<Control>().First(c => c.Name == name);
        void Click(Visual view)
        {
            Draw(window);
            var at = Middle(view, 0.5, 0.5);
            window.MouseDown(at, MouseButton.Left);
            window.MouseUp(at, MouseButton.Left);
            Draw(window);
        }
        Point Middle(Visual view, double x, double y) => view.TranslatePoint(new Point(view.Bounds.Width * x, view.Bounds.Height * y), window)!.Value;

        reference.OpenOwnPage(byName["Symbols"]);
        Draw(window);
        var alone = PaneView("Symbols");   // one item open: its own header, no bar, no tabs needed but there
        Assert.True(Named(alone, ReferenceItemView.HeaderName).IsEffectivelyVisible);
        Assert.Equal(24, Named(alone, "Page").Margin.Left);
        Assert.False(Named(alone, ReferenceItemView.PaneBarName).IsEffectivelyVisible);
        reference.AddToView(byName["First encounter"]);
        reference.AddToView(byName["Second encounter"]);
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
        // With several, each pane's only header is a bar as wide as the pane, filled so a press anywhere on it lands on it.
        foreach (var name in new[] { "Symbols", "First encounter", "Second encounter" })
        {
            var pane = PaneView(name);
            var paneBar = (Border)Named(pane, ReferenceItemView.PaneBarName);
            Assert.True(paneBar.IsEffectivelyVisible);
            Assert.False(Named(pane, ReferenceItemView.HeaderName).IsEffectivelyVisible);
            Assert.Equal(pane.Bounds.Width, paneBar.Bounds.Width, 1);
            Assert.True(paneBar.Bounds.Height >= 28);
            Assert.NotNull(paneBar.Background);
            Assert.NotNull(paneBar.Cursor);
            Assert.True(Named(pane, "Page").Margin.Left <= 4);   // a zoomed picture loses little at its sides
            var barButtons = paneBar.GetVisualDescendants().OfType<Button>().Where(b => b.IsEffectivelyVisible).ToList();
            Assert.All(barButtons, b => Assert.NotSame(paneBar.Cursor, b.Cursor));   // buttons keep the pointer, not the move cursor
            var right = pane.TranslatePoint(new Point(pane.Bounds.Width, 0), window)!.Value.X;
            Assert.All(paneBar.GetVisualDescendants().OfType<Button>().Where(b => b.IsEffectivelyVisible), b => Assert.True(b.TranslatePoint(new Point(b.Bounds.Width, 0), window)!.Value.X <= right + 0.5, $"{AutomationName(b)} runs past {name}"));
        }
        // A divider stands out from what's behind the panes, so it's easy to find and drag.
        var frame = ((Avalonia.Media.ISolidColorBrush)window.FindResource(window.ActualThemeVariant, "FrameBrush")!).Color;
        Assert.All(row.Children.OfType<GridSplitter>(), d => Assert.NotEqual(frame, Assert.IsAssignableFrom<Avalonia.Media.ISolidColorBrush>(d.Background).Color));
        var bar = Named(PaneView("Second encounter"), ReferenceItemView.PaneBarName);

        // Added beside the others, a web page card shows its website; the one opened for its notes doesn't.
        SiteView SiteIn(string name) => PaneView(name).GetVisualDescendants().OfType<SiteView>().Single();
        Assert.True(SiteIn("Second encounter").IsEffectivelyVisible);
        Assert.Equal(new Uri("https://x.example/second"), SiteIn("Second encounter").WebView!.Source);
        Assert.False(SiteIn("Symbols").IsEffectivelyVisible);
        var secondSite = SiteIn("Second encounter").WebView;
        var secondView = PaneView("Second encounter").GetVisualDescendants().OfType<ReferenceItemView>().Single();

        // Drag the second encounter by it, near its end, onto the bottom edge of the symbols.
        var from = Middle(bar, 0.3, 0.5);
        var onto = Middle(PaneView("Symbols"), 0.5, 0.92);
        window.MouseDown(from, MouseButton.Left);
        window.MouseMove(new Point(from.X - 20, from.Y));
        window.MouseMove(onto);
        Assert.False(SiteIn("First encounter").WebView!.IsVisible);   // hidden while dragging, so the shading shows over its pane
        window.MouseUp(onto, MouseButton.Left);
        Draw(window);
        Assert.True(SiteIn("First encounter").WebView!.IsVisible);

        Assert.Equal("[[Symbols / Second encounter] | First encounter]", Describe(reference.Panes.Root));
        Assert.Same(secondView, PaneView("Second encounter").GetVisualDescendants().OfType<ReferenceItemView>().Single());   // moved, a picture keeps its zoom
        Assert.Same(secondSite, SiteIn("Second encounter").WebView);   // and a website its page

        // Its bar switches between the website and its notes.
        Click(PaneView("Second encounter").GetVisualDescendants().OfType<Button>().Single(b => b.IsEffectivelyVisible && AutomationName(b) == "Website or notes"));
        Assert.False(SiteIn("Second encounter").IsEffectivelyVisible);
        Click(PaneView("Second encounter").GetVisualDescendants().OfType<Button>().Single(b => b.IsEffectivelyVisible && AutomationName(b) == "Website or notes"));
        Assert.True(SiteIn("Second encounter").IsEffectivelyVisible);
        Assert.Same(first, PaneView("First encounter"));   // the same view, so a picture keeps its zoom
        Assert.Contains(panes.GetVisualDescendants().OfType<Grid>(), g => g.RowDefinitions.Count == 3);

        // A drop in the middle of a pane is no target. This drag starts on a button on the bar, which drags too.
        var button = PaneView("First encounter").GetVisualDescendants().OfType<Button>().Single(b => b.IsEffectivelyVisible && AutomationName(b) == "Add another");
        from = Middle(button, 0.5, 0.5);
        onto = Middle(PaneView("Symbols"), 0.5, 0.5);
        window.MouseDown(from, MouseButton.Left);
        window.MouseMove(new Point(from.X - 20, from.Y));
        window.MouseMove(onto);
        window.MouseUp(onto, MouseButton.Left);
        Assert.Equal("[[Symbols / Second encounter] | First encounter]", Describe(reference.Panes.Root));

        // A plain click on a button on the bar still clicks it.
        var close = PaneView("First encounter").GetVisualDescendants().OfType<Button>().Single(b => b.IsEffectivelyVisible && AutomationName(b) == "Close this one");
        var onClose = Middle(close, 0.5, 0.5);
        window.MouseDown(onClose, MouseButton.Left);
        window.MouseUp(onClose, MouseButton.Left);
        Draw(window);
        Assert.Equal("[Symbols / Second encounter]", Describe(reference.Panes.Root));

        // The bar's menu is the pane's own: the same menu as the item's header, for this item.
        var more = PaneView("Second encounter").GetVisualDescendants().OfType<Button>().Single(b => b.IsEffectivelyVisible && AutomationName(b) == "Item actions");
        Click(more);
        var menu = Assert.IsType<MenuFlyout>(more.Flyout);
        Assert.True(menu.IsOpen);
        var addAnother = Assert.Single(menu.Items.OfType<MenuItem>(), m => m.Header as string == "Add another...");
        Assert.Same(Item("Second encounter"), addAnother.DataContext);
        menu.Hide();

        // All of Reference is a tab away, and a card clicked there joins what's open on the right.
        var tabs = screen.FindControl<Control>("Tabs")!;
        Assert.True(tabs.IsVisible);
        Click(tabs.GetVisualDescendants().OfType<Button>().Single(b => AutomationName(b) == "All reference"));
        Assert.False(panes.IsVisible);
        var card = screen.GetVisualDescendants().OfType<Button>().Single(b => b.IsEffectivelyVisible && AutomationName(b) == "First encounter");
        Click(card);
        Assert.True(panes.IsVisible);
        Assert.Equal("[[Symbols / Second encounter] | First encounter]", Describe(reference.Panes.Root));

        // Pointing at a card shows Add and Open alone across the bottom of its picture.
        Click(tabs.GetVisualDescendants().OfType<Button>().Single(b => AutomationName(b) == "All reference"));
        var symbolsCard = screen.GetVisualDescendants().OfType<Button>().Single(b => b.IsEffectivelyVisible && AutomationName(b) == "Symbols");
        Button OnCard(Button tile, string name) => tile.GetVisualDescendants().OfType<Button>().Single(b => AutomationName(b) == name);
        var openAlone = OnCard(symbolsCard, "Open alone");
        Assert.True(openAlone.IsEffectivelyVisible);
        Assert.Equal(0, openAlone.Opacity);   // until pointed at
        window.MouseMove(Middle(symbolsCard, 0.5, 0.3));
        Draw(window);
        Assert.Equal(1, openAlone.Opacity);
        Assert.Equal(1, OnCard(symbolsCard, "Add to what's open").Opacity);
        var tileBottom = symbolsCard.TranslatePoint(new Point(0, 150), window)!.Value.Y;   // the picture is the card's top 150 pixels
        Assert.True(Math.Abs(openAlone.TranslatePoint(new Point(0, openAlone.Bounds.Height), window)!.Value.Y - tileBottom) < 16);
        Click(openAlone);
        Assert.Equal("Symbols", Describe(reference.Panes.Root));

        // A page from the sidebar shows its website, with only a page's choices on its bar.
        reference.AddSidebarPage("Raid map", new Uri("https://maps.example/raid"));
        Draw(window);
        Assert.True(SiteIn("Raid map").IsEffectivelyVisible);
        var raidButtons = Named(PaneView("Raid map"), ReferenceItemView.PaneBarName).GetVisualDescendants().OfType<Button>().Where(b => b.IsEffectivelyVisible).Select(AutomationName).ToList();
        Assert.Equal(["Add another", "Page actions", "Close this one"], raidButtons);

        Click(tabs.GetVisualDescendants().OfType<Button>().Single(b => AutomationName(b) == "Close all"));   // beside the tabs, whichever is shown
        Assert.Empty(reference.Panes.Panes);
        Assert.False(panes.IsVisible);
        Assert.False(tabs.IsVisible);
        symbolsCard = screen.GetVisualDescendants().OfType<Button>().Single(b => b.IsEffectivelyVisible && AutomationName(b) == "Symbols");
        Assert.False(OnCard(symbolsCard, "Open alone").IsEffectivelyVisible);   // nothing open to add to
        window.Close();
        main.Notes.Dispose();
        main.Lists.Dispose();
    }
}
