using Avalonia.Headless.XUnit;
using Sidecar.App.Services.Dialogs;
using Sidecar.Core.Lists;

namespace Sidecar.App.UiTests;

/// <summary>Opens the real reference form in a window without a screen, fills it in and clicks its buttons.</summary>
public sealed class ReferenceDialogTests
{
    private readonly DialogDriver driver = new();
    private readonly ReferenceDialog dialogs;

    public ReferenceDialogTests() => dialogs = new ReferenceDialog(driver.Owner);

    [AvaloniaFact]
    public async Task A_reference_item_needs_a_title_and_says_what_it_asks_for()
    {
        var answer = dialogs.EditReference(new ReferenceForm("Edit", [], "", "", null, []));
        var dialog = driver.FindDialog();
        Assert.True(DialogDriver.ShowsText(dialog, "Its title, group, tags and where it came from."));
        DialogDriver.Click(dialog, "OK");
        Assert.True(DialogDriver.ShowsText(dialog, "Give it a title first."));

        DialogDriver.TitleBox(dialog).Text = "Map";
        DialogDriver.Click(dialog, "OK");
        Assert.Equal("Map", (await answer)!.Title);
    }

    [AvaloniaFact]
    public async Task A_changed_source_has_to_be_a_web_address_but_one_left_as_it_was_does_not()
    {
        var answer = dialogs.EditReference(new ReferenceForm("Edit", [], "Map", "", @"C:\old\map.png", []));
        var dialog = driver.FindDialog();
        var source = DialogDriver.FindBox(dialog, box => box.PlaceholderText == "Optional, a web address");
        source.Text = "map.png";
        DialogDriver.Click(dialog, "OK");
        Assert.True(DialogDriver.ShowsText(dialog, "Where it came from has to be a web address, or empty."));

        source.Text = @"C:\old\map.png";
        DialogDriver.Click(dialog, "OK");
        Assert.Equal(@"C:\old\map.png", (await answer)!.Source);
    }

    [AvaloniaFact]
    public async Task A_changed_page_address_has_to_start_with_http()
    {
        var answer = dialogs.EditReference(new ReferenceForm("Edit", [], "Wiki", "", null, []) { HasSource = false, Url = "https://wiki.example" });
        var dialog = driver.FindDialog();
        Assert.True(DialogDriver.ShowsText(dialog, "Its title, group, tags and address."));
        var url = DialogDriver.FindBox(dialog, box => box.PlaceholderText == "https://");
        url.Text = "wiki.example";
        DialogDriver.Click(dialog, "OK");
        Assert.True(DialogDriver.ShowsText(dialog, "The address has to start with http:// or https://."));

        url.Text = "https://other.example";
        DialogDriver.Click(dialog, "OK");
        Assert.Equal("https://other.example", (await answer)!.Url);
    }

    [AvaloniaFact]
    public async Task Tags_left_as_they_were_come_back_as_null_and_changed_ones_as_a_list()
    {
        var unchanged = dialogs.EditReference(new ReferenceForm("Edit", [], "Map", "", null, []) { Tags = ["maps"] });
        DialogDriver.Click(driver.FindDialog(), "OK");
        Assert.Null((await unchanged)!.Tags);

        var changed = dialogs.EditReference(new ReferenceForm("Edit", [], "Map", "", null, []) { Tags = ["maps"] });
        var dialog = driver.FindDialog();
        DialogDriver.FindBox(dialog, box => box.PlaceholderText == "Optional, with commas between them").Text = "maps, lore ,";
        DialogDriver.Click(dialog, "OK");
        Assert.Equal(["maps", "lore"], (await changed)!.Tags);
    }
}
