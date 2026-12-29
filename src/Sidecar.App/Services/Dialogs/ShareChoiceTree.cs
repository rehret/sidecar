using Avalonia;
using Avalonia.Controls;
using Avalonia.Layout;
using Sidecar.Core.Extensions;
using Sidecar.Core.Sharing;

namespace Sidecar.App.Services.Dialogs;

/// <summary>
/// The checkboxes for sharing a game or bringing one in: one per kind of part, and for lists, reference items and
/// extensions one per item under it. What the game has already is shown, but can't be ticked. Each extension links to its
/// store page, which opens in the default browser.
/// </summary>
internal sealed class ShareChoiceTree
{
    private readonly List<PartRow> rows = [];
    private bool following;   // a box being set to follow another isn't a click

    public ShareChoiceTree(IReadOnlyList<SharePart> parts)
    {
        var panel = new StackPanel { Spacing = 4 };
        foreach (var part in parts)
        {
            var row = new PartRow(part, Box(part.Label, part.IsAlreadyHere, part.StartsChosen));
            panel.Children.Add(row.Box);
            if (part.ShowsItems)
            {
                foreach (var item in part.Items)
                {
                    var box = Box(item.Label, item.IsAlreadyHere, part.StartsChosen);
                    box.IsCheckedChanged += (_, _) => FollowItems(row);
                    row.Items.Add((item, box));
                    panel.Children.Add(ItemRow(item, box));
                }
                FollowItems(row);
            }
            row.Box.IsCheckedChanged += (_, _) => FollowPart(row);
            rows.Add(row);
        }
        View = new ScrollViewer { MaxHeight = 420, Content = panel };
    }

    public Control View { get; }

    /// <summary>What's ticked, leaving out what's there already.</summary>
    public IReadOnlyList<ShareItem> Chosen => rows.SelectMany(ChosenIn).ToList();

    private static IEnumerable<ShareItem> ChosenIn(PartRow row)
    {
        if (row.Part.ShowsItems) return row.Items.Where(i => i.Box.IsChecked == true && !i.Item.IsAlreadyHere).Select(i => i.Item);
        return row.Box.IsChecked == true ? row.Part.Items.Where(i => !i.IsAlreadyHere) : [];
    }

    /// <summary>An item's box, indented under its kind, with a link to the store page for an extension.</summary>
    private static Control ItemRow(ShareItem item, CheckBox box)
    {
        var row = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 8, Margin = new Thickness(24, 0, 0, 0) };
        row.Children.Add(box);
        if (item.Kind == SharePartKind.Extensions)
        {
            var link = new HyperlinkButton { Content = "Store page", NavigateUri = StoreLink.AddressOf(item.Key), VerticalAlignment = VerticalAlignment.Center };
            ToolTip.SetTip(link, "Opens in your browser");
            row.Children.Add(link);
        }
        return row;
    }

    private static CheckBox Box(string label, bool alreadyHere, bool startsChosen) => new()
    {
        Content = alreadyHere ? $"{label} (already here)" : label,
        IsEnabled = !alreadyHere,
        IsChecked = !alreadyHere && startsChosen,
    };

    /// <summary>Ticking a kind ticks everything under it that can be.</summary>
    private void FollowPart(PartRow row)
    {
        if (following || row.Box.IsChecked is not { } on) return;
        following = true;
        foreach (var (_, box) in row.Items) if (box.IsEnabled) box.IsChecked = on;
        following = false;
    }

    /// <summary>A kind shows ticked when all under it are, empty when none are, and in between otherwise.</summary>
    private void FollowItems(PartRow row)
    {
        if (following) return;
        var open = row.Items.Where(i => i.Box.IsEnabled).ToList();
        if (open.Count == 0) return;
        following = true;
        row.Box.IsChecked = open.All(i => i.Box.IsChecked == true) ? true : open.All(i => i.Box.IsChecked != true) ? false : null;
        following = false;
    }

    private sealed record PartRow(SharePart Part, CheckBox Box)
    {
        public List<(ShareItem Item, CheckBox Box)> Items { get; } = [];
    }
}
