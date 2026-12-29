using Avalonia.Controls;
using Avalonia.Headless.XUnit;
using Avalonia.LogicalTree;
using Sidecar.App.Services.Dialogs;
using Sidecar.Core.Sharing;

namespace Sidecar.App.UiTests;

/// <summary>The checkbox tree for sharing a game and bringing one in, and the choice of where it goes, in real windows.</summary>
public sealed class ShareDialogsTests
{
    private readonly DialogDriver driver = new();
    private readonly SettingsDialogs dialogs;

    public ShareDialogsTests() => dialogs = new SettingsDialogs(driver.Owner);

    private static CheckBox Box(Window dialog, string text) =>
        dialog.GetLogicalDescendants().OfType<CheckBox>().Single(b => b.Content as string == text);

    private static ShareItem Item(SharePartKind kind, string key, bool here = false) => new(kind, key, key) { IsAlreadyHere = here };

    [AvaloniaFact]
    public async Task Setup_starts_ticked_notes_dont_and_what_is_here_already_cant_be_ticked()
    {
        var parts = new[]
        {
            new SharePart(SharePartKind.Pages, [Item(SharePartKind.Pages, "0"), Item(SharePartKind.Pages, "1", here: true)], false),
            new SharePart(SharePartKind.Lists, [Item(SharePartKind.Lists, "Exotics"), Item(SharePartKind.Lists, "Titles", here: true)], true),
            new SharePart(SharePartKind.Notes, [Item(SharePartKind.Notes, "Raid.md")], false),
        };
        var answer = dialogs.ChooseShareParts("Add to Destiny 2", "Tick what comes in.", parts, "Add");
        var dialog = driver.FindDialog();

        Assert.True(Box(dialog, "Pages").IsChecked);
        Assert.True(Box(dialog, "Exotics").IsChecked);
        Assert.False(Box(dialog, "Titles (already here)").IsEnabled);
        Assert.False(Box(dialog, "Notes").IsChecked);

        DialogDriver.Click(dialog, "Add");
        Assert.Equal(["0", "Exotics"], (await answer)!.Select(i => i.Key));   // the page that's here isn't added again
    }

    [AvaloniaFact]
    public async Task Unticking_a_kind_unticks_its_items_and_one_item_leaves_it_in_between()
    {
        var parts = new[] { new SharePart(SharePartKind.Reference, [Item(SharePartKind.Reference, "Builds"), Item(SharePartKind.Reference, "Puzzles")], true) };
        var answer = dialogs.ChooseShareParts("Share Destiny 2", "Tick what goes in the file.", parts, "Save...");
        var dialog = driver.FindDialog();

        Box(dialog, "Puzzles").IsChecked = false;
        Assert.Null(Box(dialog, "Reference").IsChecked);
        Box(dialog, "Reference").IsChecked = false;
        Assert.False(Box(dialog, "Builds").IsChecked);
        Box(dialog, "Builds").IsChecked = true;

        DialogDriver.Click(dialog, "Save...");
        Assert.Equal(["Builds"], (await answer)!.Select(i => i.Key));
    }

    [AvaloniaFact]
    public async Task Each_extension_links_to_its_store_page()
    {
        const string id = "ddkjiahejlhfcafbddmgiahcphecmpfh";
        var parts = new[] { new SharePart(SharePartKind.Extensions, [new ShareItem(SharePartKind.Extensions, id, "uBlock Origin Lite"), Item(SharePartKind.Extensions, "aaaabbbbccccddddeeeeffffgggghhhh", here: true)], true) };
        _ = dialogs.ChooseShareParts("Add to Destiny 2", "Tick what comes in.", parts, "Add");
        var dialog = driver.FindDialog();

        var links = dialog.GetLogicalDescendants().OfType<HyperlinkButton>().ToList();
        Assert.Equal([$"https://chromewebstore.google.com/detail/{id}", "https://chromewebstore.google.com/detail/aaaabbbbccccddddeeeeffffgggghhhh"], links.Select(l => l.NavigateUri?.AbsoluteUri));
        Assert.All(links, l => Assert.True(l.IsEnabled));   // one already here can still be looked at
        DialogDriver.Click(dialog, "Cancel");
    }

    [AvaloniaFact]
    public async Task Where_it_goes_starts_on_the_game_picked_and_can_be_a_new_game()
    {
        var answer = dialogs.ChooseSharedGameTarget("Destiny 2", [("destiny-2", "Destiny 2"), ("warframe", "Warframe")], "destiny-2");
        var dialog = driver.FindDialog();

        Assert.True(dialog.GetLogicalDescendants().OfType<RadioButton>().Single(r => r.Content as string == "Add to Destiny 2").IsChecked);
        dialog.GetLogicalDescendants().OfType<RadioButton>().Single(r => r.Content as string == "A new game called Destiny 2").IsChecked = true;

        DialogDriver.Click(dialog, "Next");
        Assert.Equal(new SharedGameTarget(null), await answer);
    }
}
