using Avalonia.Controls;
using Avalonia.Headless.XUnit;
using Avalonia.LogicalTree;
using Sidecar.App.Services.Dialogs;
using Sidecar.Core.Config;

namespace Sidecar.App.UiTests;

/// <summary>Opens the real settings dialogs in a window without a screen and clicks their buttons.</summary>
public sealed class SettingsDialogsTests : IDisposable
{
    private const string OnePixelPng = "iVBORw0KGgoAAAANSUhEUgAAAAEAAAABCAYAAAAfFcSJAAAADUlEQVR42mP8z8DwHwAFBQIAX8jx0gAAAABJRU5ErkJggg==";

    private readonly DialogDriver driver = new();
    private readonly SettingsDialogs dialogs;
    private readonly string folder = Directory.CreateTempSubdirectory("sidecar-ui-pictures").FullName;

    public SettingsDialogsTests() => dialogs = new SettingsDialogs(driver.Owner);

    public void Dispose() { try { Directory.Delete(folder, true); } catch (IOException) { } }

    [AvaloniaFact]
    public async Task Unused_pictures_are_shown_small_with_their_names_and_games_before_they_go()
    {
        var shown = Path.Combine(folder, "2026-12-26-1.png");
        var broken = Path.Combine(folder, "broken.png");
        File.WriteAllBytes(shown, Convert.FromBase64String(OnePixelPng));
        File.WriteAllBytes(broken, [1, 2, 3]);
        var answer = dialogs.ConfirmPictureCleanup([new UnusedPicture("Warframe", shown, 2048), new UnusedPicture("Marathon", broken, 1024)], null);
        var dialog = driver.FindDialog();

        Assert.True(DialogDriver.ShowsText(dialog, "These 2 pictures in your games aren't used by any note, text, card or list, 3 KB in all. Send them to the Recycle Bin?"));
        foreach (var text in new[] { "2026-12-26-1.png", "broken.png", "Warframe", "Marathon" }) Assert.True(DialogDriver.ShowsText(dialog, text), text);
        Assert.NotNull(Assert.Single(dialog.GetLogicalDescendants().OfType<Image>()).Source);   // a picture that can't be read has only its name

        DialogDriver.Click(dialog, "Send to Recycle Bin");
        Assert.True(await answer);
    }

    [AvaloniaFact]
    public async Task One_games_pictures_leave_out_the_game_and_can_be_kept()
    {
        var shown = Path.Combine(folder, "map.png");
        File.WriteAllBytes(shown, Convert.FromBase64String(OnePixelPng));
        var answer = dialogs.ConfirmPictureCleanup([new UnusedPicture("Warframe", shown, 3 * 1024 * 1024 / 2)], "Warframe");
        var dialog = driver.FindDialog();

        Assert.True(DialogDriver.ShowsText(dialog, "This picture in Warframe isn't used by any note, text, card or list, 1.5 MB in all. Send it to the Recycle Bin?"));
        Assert.False(DialogDriver.ShowsText(dialog, "Warframe"));   // only in the message, not under the picture

        DialogDriver.Click(dialog, "Cancel");
        Assert.False(await answer);
    }
}
