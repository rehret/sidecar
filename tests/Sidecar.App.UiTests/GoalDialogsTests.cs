using Avalonia.Headless.XUnit;
using Sidecar.App.Services.Dialogs;
using Sidecar.Core.Lists;
using Sidecar.Core.Lists.Needs;

namespace Sidecar.App.UiTests;

/// <summary>Opens the real goal forms in a window without a screen, fills them in and clicks their buttons.</summary>
public sealed class GoalDialogsTests
{
    private readonly DialogDriver driver = new();
    private readonly GoalDialogs dialogs;

    public GoalDialogsTests() => dialogs = new GoalDialogs(driver.Owner);

    [AvaloniaFact]
    public async Task A_need_amount_has_to_be_a_whole_number_of_one_or_more()
    {
        var answer = dialogs.EditNeed(new RequirementChange("Alloy", null, false, false, false));
        var dialog = driver.FindDialog();
        DialogDriver.FindBox(dialog, box => box.PlaceholderText == "Optional").Text = "0";
        DialogDriver.Click(dialog, "OK");
        Assert.False(answer.IsCompleted);
        Assert.True(DialogDriver.ShowsText(dialog, "The amount has to be a whole number, 1 or more."));

        DialogDriver.FindBox(dialog, box => box.PlaceholderText == "Optional").Text = " 12 ";
        DialogDriver.Click(dialog, "OK");
        Assert.Equal(12, (await answer)!.Amount);
    }

    [AvaloniaFact]
    public async Task A_need_without_a_name_says_so_before_a_wrong_amount()
    {
        var answer = dialogs.EditNeed(new RequirementChange("Alloy", null, false, false, false));
        var dialog = driver.FindDialog();
        DialogDriver.FindBox(dialog, box => box.Text == "Alloy").Text = " ";
        DialogDriver.FindBox(dialog, box => box.PlaceholderText == "Optional").Text = "lots";
        DialogDriver.Click(dialog, "OK");
        Assert.True(DialogDriver.ShowsText(dialog, "Give it a name first."));
        Assert.False(DialogDriver.ShowsText(dialog, "The amount has to be a whole number, 1 or more."));

        DialogDriver.Click(dialog, "Cancel");
        Assert.Null(await answer);
    }

    [AvaloniaFact]
    public async Task Starting_a_goal_with_no_lists_needs_a_name_for_the_new_one()
    {
        var answer = dialogs.StartGoal(new StartForm("Boss", "", [], AsksLookup: false));
        var dialog = driver.FindDialog();
        var name = DialogDriver.FindBox(dialog, box => box.PlaceholderText == "What the list is called");
        name.Text = "";
        DialogDriver.Click(dialog, "Start");
        Assert.False(answer.IsCompleted);

        name.Text = "Bosses";
        DialogDriver.Click(dialog, "Start");
        Assert.Equal(new StartAnswer("Boss", null, null, "Bosses"), await answer);
    }

    [AvaloniaFact]
    public async Task Starting_a_goal_in_a_list_there_is_gives_its_file()
    {
        var list = new GoalListDefinition("bosses.yaml", "lists/bosses.yaml", "Bosses", false, [], []);
        var answer = dialogs.StartGoal(new StartForm("Boss", "boss", [list], AsksLookup: true));
        DialogDriver.Click(driver.FindDialog(), "Start");
        Assert.Equal(new StartAnswer("Boss", "boss", "bosses.yaml", null), await answer);
    }
}
