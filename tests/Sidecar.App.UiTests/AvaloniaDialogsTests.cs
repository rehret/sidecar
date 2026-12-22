using Avalonia.Controls;
using Avalonia.Headless.XUnit;
using Avalonia.Interactivity;
using Avalonia.LogicalTree;
using Avalonia.Threading;
using Sidecar.App.Services;
using Sidecar.Core.Lists;

namespace Sidecar.App.UiTests;

/// <summary>Opens the real dialogs in a window without a screen, fills them in and clicks their buttons.</summary>
public sealed class AvaloniaDialogsTests
{
    private readonly Window owner = new();
    private readonly AvaloniaDialogs dialogs;

    public AvaloniaDialogsTests()
    {
        owner.Show();
        dialogs = new AvaloniaDialogs(owner);
    }

    [AvaloniaFact]
    public async Task A_need_amount_has_to_be_a_whole_number_of_one_or_more()
    {
        var answer = dialogs.EditNeed(new RequirementChange("Alloy", null, false, false, false));
        var dialog = FindDialog();
        FindBox(dialog, box => box.PlaceholderText == "Optional").Text = "0";
        Click(dialog, "OK");
        Assert.False(answer.IsCompleted);
        Assert.True(ShowsText(dialog, "The amount has to be a whole number, 1 or more."));

        FindBox(dialog, box => box.PlaceholderText == "Optional").Text = " 12 ";
        Click(dialog, "OK");
        Assert.Equal(12, (await answer)!.Amount);
    }

    [AvaloniaFact]
    public async Task A_need_without_a_name_says_so_before_a_wrong_amount()
    {
        var answer = dialogs.EditNeed(new RequirementChange("Alloy", null, false, false, false));
        var dialog = FindDialog();
        FindBox(dialog, box => box.Text == "Alloy").Text = " ";
        FindBox(dialog, box => box.PlaceholderText == "Optional").Text = "lots";
        Click(dialog, "OK");
        Assert.True(ShowsText(dialog, "Give it a name first."));
        Assert.False(ShowsText(dialog, "The amount has to be a whole number, 1 or more."));

        Click(dialog, "Cancel");
        Assert.Null(await answer);
    }

    [AvaloniaFact]
    public async Task A_reference_item_needs_a_title_and_says_what_it_asks_for()
    {
        var answer = dialogs.EditReference(new ReferenceForm("Edit", [], "", "", null, []));
        var dialog = FindDialog();
        Assert.True(ShowsText(dialog, "Its title, group, tags and where it came from."));
        Click(dialog, "OK");
        Assert.True(ShowsText(dialog, "Give it a title first."));

        TitleBox(dialog).Text = "Map";
        Click(dialog, "OK");
        Assert.Equal("Map", (await answer)!.Title);
    }

    [AvaloniaFact]
    public async Task A_changed_source_has_to_be_a_web_address_but_one_left_as_it_was_does_not()
    {
        var answer = dialogs.EditReference(new ReferenceForm("Edit", [], "Map", "", @"C:\old\map.png", []));
        var dialog = FindDialog();
        var source = FindBox(dialog, box => box.PlaceholderText == "Optional, a web address");
        source.Text = "map.png";
        Click(dialog, "OK");
        Assert.True(ShowsText(dialog, "Where it came from has to be a web address, or empty."));

        source.Text = @"C:\old\map.png";
        Click(dialog, "OK");
        Assert.Equal(@"C:\old\map.png", (await answer)!.Source);
    }

    [AvaloniaFact]
    public async Task A_changed_page_address_has_to_start_with_http()
    {
        var answer = dialogs.EditReference(new ReferenceForm("Edit", [], "Wiki", "", null, []) { HasSource = false, Url = "https://wiki.example" });
        var dialog = FindDialog();
        Assert.True(ShowsText(dialog, "Its title, group, tags and address."));
        var url = FindBox(dialog, box => box.PlaceholderText == "https://");
        url.Text = "wiki.example";
        Click(dialog, "OK");
        Assert.True(ShowsText(dialog, "The address has to start with http:// or https://."));

        url.Text = "https://other.example";
        Click(dialog, "OK");
        Assert.Equal("https://other.example", (await answer)!.Url);
    }

    [AvaloniaFact]
    public async Task Tags_left_as_they_were_come_back_as_null_and_changed_ones_as_a_list()
    {
        var unchanged = dialogs.EditReference(new ReferenceForm("Edit", [], "Map", "", null, []) { Tags = ["maps"] });
        Click(FindDialog(), "OK");
        Assert.Null((await unchanged)!.Tags);

        var changed = dialogs.EditReference(new ReferenceForm("Edit", [], "Map", "", null, []) { Tags = ["maps"] });
        var dialog = FindDialog();
        FindBox(dialog, box => box.PlaceholderText == "Optional, with commas between them").Text = "maps, lore ,";
        Click(dialog, "OK");
        Assert.Equal(["maps", "lore"], (await changed)!.Tags);
    }

    [AvaloniaFact]
    public async Task Starting_a_goal_with_no_lists_needs_a_name_for_the_new_one()
    {
        var answer = dialogs.StartGoal(new StartForm("Boss", "", [], AsksLookup: false));
        var dialog = FindDialog();
        var name = FindBox(dialog, box => box.PlaceholderText == "What the list is called");
        name.Text = "";
        Click(dialog, "Start");
        Assert.False(answer.IsCompleted);

        name.Text = "Bosses";
        Click(dialog, "Start");
        Assert.Equal(new StartAnswer("Boss", null, null, "Bosses"), await answer);
    }

    [AvaloniaFact]
    public async Task Starting_a_goal_in_a_list_there_is_gives_its_file()
    {
        var list = new GoalListDefinition("bosses.yaml", "lists/bosses.yaml", "Bosses", false, [], []);
        var answer = dialogs.StartGoal(new StartForm("Boss", "boss", [list], AsksLookup: true));
        Click(FindDialog(), "Start");
        Assert.Equal(new StartAnswer("Boss", "boss", "bosses.yaml", null), await answer);
    }

    private Window FindDialog()
    {
        Dispatcher.UIThread.RunJobs();
        return Assert.Single(owner.OwnedWindows);
    }

    private static TextBox TitleBox(Window dialog) => FindBox(dialog, box => box.PlaceholderText == "What you'd look for");

    private static TextBox FindBox(Window dialog, Func<TextBox, bool> matches) =>
        dialog.GetLogicalDescendants().OfType<TextBox>().Single(matches);

    private static bool ShowsText(Window dialog, string text) =>
        dialog.GetLogicalDescendants().OfType<TextBlock>().Any(block => block.IsVisible && block.Text == text);

    private static void Click(Window dialog, string buttonText)
    {
        var button = dialog.GetLogicalDescendants().OfType<Button>().Single(button => Equals(button.Content, buttonText));
        button.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
        Dispatcher.UIThread.RunJobs();
    }
}
