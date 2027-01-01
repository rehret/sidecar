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
        Border PaneView(string name) => panes.GetVisualDescendants().OfType<Border>().Single(b => b.Child is ContentControl c && c.Content == Item(name));
        Point Middle(Visual view, double x, double y) => view.TranslatePoint(new Point(view.Bounds.Width * x, view.Bounds.Height * y), window)!.Value;

        reference.OpenOwnPage(byName["Symbols"]);
        reference.OpenBeside(byName["First encounter"]);
        reference.OpenBeside(byName["Second encounter"]);
        Draw(window);

        var row = panes.GetVisualDescendants().OfType<Grid>().First(g => g.ColumnDefinitions.Count == 5);
        Assert.Equal(2, row.Children.OfType<GridSplitter>().Count());
        var first = PaneView("First encounter");
        foreach (var name in new[] { "Symbols", "First encounter", "Second encounter" })
        {
            var pane = PaneView(name);
            var right = pane.TranslatePoint(new Point(pane.Bounds.Width, 0), window)!.Value.X;
            var paneHeader = pane.GetVisualDescendants().OfType<Control>().First(c => c.Name == ReferenceItemView.HeaderName);
            Assert.All(paneHeader.GetVisualDescendants().OfType<Button>().Where(b => b.IsEffectivelyVisible), b => Assert.True(b.TranslatePoint(new Point(b.Bounds.Width, 0), window)!.Value.X <= right + 0.5, $"{AutomationName(b)} runs past {name}"));
        }

        // Drag the second encounter by a button on its header, a narrow pane's header being mostly buttons, onto the bottom edge of the symbols.
        var button = PaneView("Second encounter").GetVisualDescendants().OfType<Button>().Single(b => Avalonia.Automation.AutomationProperties.GetName(b) == "Open beside");
        var from = Middle(button, 0.5, 0.5);
        var onto = Middle(PaneView("Symbols"), 0.5, 0.92);
        window.MouseDown(from, MouseButton.Left);
        window.MouseMove(new Point(from.X - 20, from.Y));
        window.MouseMove(onto);
        window.MouseUp(onto, MouseButton.Left);
        Draw(window);

        Assert.Equal("[[Symbols / Second encounter] | First encounter]", Describe(reference.Panes.Root));
        Assert.Same(first, PaneView("First encounter"));   // the same view, so a picture keeps its zoom
        Assert.Contains(panes.GetVisualDescendants().OfType<Grid>(), g => g.RowDefinitions.Count == 3);

        // A drop in the middle of a pane is no target.
        var header = PaneView("First encounter").GetVisualDescendants().OfType<Control>().First(c => c.Name == ReferenceItemView.HeaderName);
        from = Middle(header, 0.05, 0.5);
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
