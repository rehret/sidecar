using Autofac;
using Avalonia.Controls;
using Avalonia.Headless.XUnit;
using Avalonia.LogicalTree;
using Avalonia.Automation;
using Avalonia.VisualTree;
using Sidecar.App.ViewModels;
using Sidecar.App.Views.Reference;
using Sidecar.Core.Config;

namespace Sidecar.App.UiTests;

/// <summary>Reference items open beside each other in a real window: a column each, with a divider between.</summary>
public sealed class SideBySideTests : IDisposable
{
    private readonly string folder = Directory.CreateTempSubdirectory("sidecar-beside").FullName;

    public void Dispose() => Directory.Delete(folder, true);

    [AvaloniaFact]
    public async Task Each_item_open_beside_gets_a_column_and_a_divider_and_keeps_it_while_open()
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
        var window = new Window { Width = 1200, Height = 800 };
        using var parts = SidecarParts.BeginWindow(app, window);
        var main = parts.Resolve<MainViewModel>();
        var reference = main.Reference;
        reference.Show(GameLibrary.LoadGame(game));
        await reference.Reading;
        var screen = new ReferenceScreen { DataContext = reference };
        window.Content = screen;
        window.Show();
        var items = screen.FindControl<Grid>("OpenItems")!;
        var byName = reference.Cards.ToDictionary(c => c.Name, c => c.Item);

        reference.OpenOwnPage(byName["Symbols"]);
        reference.OpenBeside(byName["First encounter"]);
        reference.OpenBeside(byName["Second encounter"]);

        Assert.Equal(5, items.ColumnDefinitions.Count);
        window.UpdateLayout();
        var switches = items.GetVisualDescendants().OfType<Button>().Where(b => AutomationProperties.GetName(b) == "Stack them" && b.IsEffectivelyVisible).ToList();
        Assert.Equal(3, switches.Count);   // on the first one too
        Assert.Equal(2, items.Children.OfType<GridSplitter>().Count());
        var first = items.Children.OfType<ContentControl>().Single(c => c.Content == reference.Beside[0]);
        Assert.Equal(2, Grid.GetColumn(first));

        reference.Beside[1].CloseBesideCommand.Execute(null);
        Assert.Equal(3, items.ColumnDefinitions.Count);
        Assert.Same(first, items.Children.OfType<ContentControl>().Single(c => c.Content == reference.Beside[0]));   // the same view, so a picture keeps its zoom

        reference.SwitchStackingCommand.Execute(null);   // one above the other
        Assert.Single(items.ColumnDefinitions);
        Assert.Equal(3, items.RowDefinitions.Count);
        Assert.Equal(2, Grid.GetRow(first));
        Assert.Same(first, items.Children.OfType<ContentControl>().Single(c => c.Content == reference.Beside[0]));
        Assert.Equal(GridResizeDirection.Rows, items.Children.OfType<GridSplitter>().Single().ResizeDirection);

        reference.CloseItem();
        Assert.Single(items.ColumnDefinitions);
        Assert.Single(items.RowDefinitions);
        Assert.False(items.IsVisible);
        window.Close();
        main.Notes.Dispose();
        main.Lists.Dispose();
    }
}
