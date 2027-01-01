using Sidecar.App.ViewModels.Reference;

namespace Sidecar.App.Tests;

/// <summary>Panes split, moved, replaced and closed, as when reference items are arranged by dragging.</summary>
public sealed class PaneLayoutTests
{
    private readonly PaneLayout<string> layout = new();

    /// <summary>The layout as text: columns joined by |, rows by /, a split in brackets, each share after @ when they differ.</summary>
    private static string Describe(PaneNode<string>? node) => node switch
    {
        null => "",
        ItemPane<string> pane => pane.Item,
        PaneSplit<string> split => "[" + string.Join(split.Direction == SplitDirection.Columns ? " | " : " / ", split.Children.Select(Describe)) + "]",
        _ => "?",
    };

    private string Shown => Describe(layout.Root);

    private ItemPane<string> Pane(string name) => layout.Find(name)!;

    [Fact]
    public void A_pane_splits_on_any_edge_and_a_split_in_the_same_direction_takes_one_more()
    {
        layout.Start("Symbols");
        layout.Split(Pane("Symbols"), "First", PaneEdge.Right);
        Assert.Equal("[Symbols | First]", Shown);

        layout.Split(Pane("First"), "Second", PaneEdge.Right);   // one row of three, not a nest
        Assert.Equal("[Symbols | First | Second]", Shown);

        layout.Split(Pane("First"), "Map", PaneEdge.Top);
        Assert.Equal("[Symbols | [Map / First] | Second]", Shown);

        layout.Split(Pane("Symbols"), "Guide", PaneEdge.Left);
        Assert.Equal("[Guide | Symbols | [Map / First] | Second]", Shown);
        Assert.Equal(["Guide", "Symbols", "Map", "First", "Second"], layout.Panes.Select(p => p.Item));
    }

    [Fact]
    public void Splitting_a_pane_halves_its_share_and_leaves_the_others_alone()
    {
        layout.Start("Symbols");
        layout.Split(Pane("Symbols"), "First", PaneEdge.Right);
        var row = (PaneSplit<string>)layout.Root!;
        layout.SetWeights(row, [3, 1]);

        layout.Split(Pane("First"), "Second", PaneEdge.Right);

        Assert.Equal([3, 0.5, 0.5], row.Weights);
    }

    [Fact]
    public void A_pane_moves_to_another_panes_edge_and_the_split_it_left_folds_away()
    {
        layout.Start("Symbols");
        layout.Split(Pane("Symbols"), "First", PaneEdge.Right);
        layout.Split(Pane("First"), "Second", PaneEdge.Bottom);
        Assert.Equal("[Symbols | [First / Second]]", Shown);

        layout.Move(Pane("Second"), Pane("Symbols"), PaneEdge.Bottom);

        Assert.Equal("[[Symbols / Second] | First]", Shown);
        Assert.All(layout.Panes, p => Assert.Same(p, layout.Find(p.Item)));
    }

    [Fact]
    public void Moving_the_middle_of_a_nest_out_flattens_what_is_left_into_its_parent()
    {
        layout.Start("A");
        layout.Split(Pane("A"), "B", PaneEdge.Right);
        layout.Split(Pane("B"), "C", PaneEdge.Bottom);
        layout.Split(Pane("C"), "D", PaneEdge.Right);
        Assert.Equal("[A | [B / [C | D]]]", Shown);

        layout.Remove(Pane("B"));   // [C | D] is left alone in the column, and joins the row around it

        Assert.Equal("[A | C | D]", Shown);
    }

    [Fact]
    public void A_pane_dropped_on_itself_or_a_pane_inside_it_changes_nothing()
    {
        layout.Start("Symbols");
        layout.Split(Pane("Symbols"), "First", PaneEdge.Right);
        var changes = 0;
        layout.Changed += () => changes++;

        layout.Move(Pane("First"), Pane("First"), PaneEdge.Left);

        Assert.Equal("[Symbols | First]", Shown);
        Assert.Equal(0, changes);
    }

    [Fact]
    public void Closing_panes_gives_their_room_to_the_rest_and_the_last_one_leaves_nothing()
    {
        layout.Start("Symbols");
        layout.Split(Pane("Symbols"), "First", PaneEdge.Right);
        layout.Split(Pane("First"), "Second", PaneEdge.Bottom);

        layout.Remove(Pane("Second"));
        Assert.Equal("[Symbols | First]", Shown);

        layout.Remove(Pane("First"));
        Assert.Equal("Symbols", Shown);
        layout.Remove(Pane("Symbols"));
        Assert.Null(layout.Root);
        Assert.Empty(layout.Panes);
    }

    [Fact]
    public void Replacing_keeps_the_pane_and_its_place()
    {
        layout.Start("Symbols");
        layout.Split(Pane("Symbols"), "First", PaneEdge.Right);
        var pane = Pane("First");

        layout.Replace(pane, "Second");

        Assert.Equal("[Symbols | Second]", Shown);
        Assert.Same(pane, Pane("Second"));
    }

    [Fact]
    public void Starting_again_clears_what_was_there()
    {
        layout.Start("Symbols");
        layout.Split(Pane("Symbols"), "First", PaneEdge.Right);

        layout.Start("Guide");

        Assert.Equal("Guide", Shown);
    }

    [Fact]
    public void Adding_puts_a_new_column_at_the_right_of_everything_as_wide_as_the_average()
    {
        layout.AddRight("Symbols");
        Assert.Equal("Symbols", Shown);

        layout.AddRight("First");
        Assert.Equal("[Symbols | First]", Shown);

        layout.Split(Pane("First"), "Second", PaneEdge.Bottom);
        layout.AddRight("Third");
        Assert.Equal("[Symbols | [First / Second] | Third]", Shown);   // joins the columns, not the rows at the right
        Assert.Equal([1, 1, 1], ((PaneSplit<string>)layout.Root!).Weights);

        layout.Move(Pane("Symbols"), Pane("Third"), PaneEdge.Bottom);
        layout.Move(Pane("First"), Pane("Third"), PaneEdge.Top);
        layout.Move(Pane("Second"), Pane("First"), PaneEdge.Top);
        Assert.Equal("[Second / First / Third / Symbols]", Shown);   // all rows now
        layout.AddRight("Fourth");
        Assert.Equal("[[Second / First / Third / Symbols] | Fourth]", Shown);
    }

    [Theory]
    [InlineData(10, 50, PaneEdge.Left)]
    [InlineData(95, 50, PaneEdge.Right)]
    [InlineData(50, 5, PaneEdge.Top)]
    [InlineData(50, 95, PaneEdge.Bottom)]
    [InlineData(20, 10, PaneEdge.Top)]     // nearer the top than the left, for its size
    [InlineData(50, 50, null)]            // the middle is no target
    [InlineData(30, 50, null)]
    public void A_drop_a_quarter_of_the_way_in_from_an_edge_or_less_lands_on_that_edge(double x, double y, PaneEdge? edge) =>
        Assert.Equal(edge, PaneLayout<string>.EdgeAt(100, 100, x, y));
}
