using Avalonia.Controls;
using Avalonia.Interactivity;
using Avalonia.LogicalTree;
using Avalonia.Threading;

namespace Sidecar.App.UiTests;

/// <summary>A window for dialogs to open over, and ways to find their fields, fill them in and click their buttons.</summary>
internal sealed class DialogDriver
{
    public Window Owner { get; } = new();

    public DialogDriver() => Owner.Show();

    /// <summary>The one dialog open over the owner window.</summary>
    public Window FindDialog()
    {
        Dispatcher.UIThread.RunJobs();
        return Assert.Single(Owner.OwnedWindows);
    }

    public static TextBox TitleBox(Window dialog) => FindBox(dialog, box => box.PlaceholderText == "What you'd look for");

    public static TextBox FindBox(Window dialog, Func<TextBox, bool> matches) =>
        dialog.GetLogicalDescendants().OfType<TextBox>().Single(matches);

    public static bool ShowsText(Window dialog, string text) =>
        dialog.GetLogicalDescendants().OfType<TextBlock>().Any(block => block.IsVisible && block.Text == text);

    public static void Click(Window dialog, string buttonText)
    {
        var button = dialog.GetLogicalDescendants().OfType<Button>().Single(button => Equals(button.Content, buttonText));
        button.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
        Dispatcher.UIThread.RunJobs();
    }
}
