using System.Globalization;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Layout;
using Avalonia.Media;
using Avalonia.Media.Imaging;
using Avalonia.Platform.Storage;
using Avalonia.VisualTree;
using Sidecar.App.Services.Pictures;
using Sidecar.App.ViewModels.Settings;
using Sidecar.App.Views.Settings;
using Sidecar.Core.Config;
using Sidecar.Core.Sharing;

namespace Sidecar.App.Services.Dialogs;

/// <summary>The forms for a game's settings: its pages, apps and look-up sites.</summary>
public sealed class SettingsDialogs(Window owner) : ISettingsDialogs
{
    public async Task<PageConfig?> EditPage(PageConfig? page, bool adding = false)
    {
        var title = new TextBox { Text = page?.Title ?? "", PlaceholderText = "Fextralife wiki" };
        var url = new TextBox { Text = page?.Url ?? "", PlaceholderText = "https://" };
        var isCard = page is { Card: not null, Url: "" };   // it has no address to change
        var form = isCard ? DialogWindow.BuildForm(("Title", title)) : DialogWindow.BuildForm(("Title", title), ("Address", url));
        var heading = adding || page is null ? "Add page" : "Edit page";
        var message = isCard ? "What the sidebar calls this card from Reference." : "A web page to open inside Sidecar.";
        PageConfig? result = null;
        var window = DialogWindow.Build(heading, message, form, DialogWindow.OkOrCancel, ok =>
        {
            if (ok) result = new PageConfig { Title = title.Text?.Trim() ?? "", Url = url.Text?.Trim() ?? "", Card = page?.Card };
        });
        window.Opened += (_, _) => title.Focus();
        await window.ShowDialog(owner);
        return result;
    }

    public async Task<AppConfig?> EditApp(AppConfig? app)
    {
        var name = new TextBox { Text = app?.Name ?? "" };
        var path = new TextBox { Text = app?.Path ?? "", PlaceholderText = @"C:\Program Files\...\app.exe" };
        var browse = new Button { Content = "Browse..." };
        var pathRow = new DockPanel();
        DockPanel.SetDock(browse, Dock.Right);
        pathRow.Children.Add(browse);
        pathRow.Children.Add(path);
        var arguments = new TextBox { Text = string.Join("\n", app?.Args ?? []), AcceptsReturn = true, Height = 80, PlaceholderText = "One argument per line" };
        var autostart = new CheckBox { Content = "Start when the game is picked", IsChecked = app?.Autostart ?? false };
        var form = DialogWindow.BuildForm(("Name", name), ("Program", pathRow), ("Arguments", arguments), ("", autostart));
        AppConfig? result = null;
        var window = DialogWindow.Build(app is null ? "Add app" : "Edit app", "A program Sidecar can start for this game.", form, DialogWindow.OkOrCancel, ok =>
        {
            if (!ok) return;
            result = new AppConfig
            {
                Name = name.Text?.Trim() ?? "",
                Path = path.Text?.Trim() ?? "",
                Args = (arguments.Text ?? "").Split('\n').Select(line => line.TrimEnd('\r')).Where(line => line.Length > 0).ToList(),
                Autostart = autostart.IsChecked == true,
            };
        });
        browse.Click += async (_, _) =>
        {
            var files = await window.StorageProvider.OpenFilePickerAsync(new FilePickerOpenOptions { Title = "Pick a program", AllowMultiple = false });
            if (files.FirstOrDefault()?.TryGetLocalPath() is not { } picked) return;
            path.Text = picked;
            if (string.IsNullOrWhiteSpace(name.Text)) name.Text = System.IO.Path.GetFileNameWithoutExtension(picked);
        };
        window.Opened += (_, _) => name.Focus();
        await window.ShowDialog(owner);
        return result;
    }

    public async Task<LookupConfig?> EditSite(SiteFormViewModel form)
    {
        LookupConfig? result = null;
        var body = new SiteForm { DataContext = form };
        const string message = "A site with a page for each thing, such as a wiki. Every goal and need gets a link to it, found by its name.";
        var buttons = new[] { (form.IsNew ? "Add" : "OK", true), ("Cancel", false) };
        var window = DialogWindow.Build(form.IsNew ? "Add site" : "Edit site", message, body, buttons, ok =>
        {
            if (ok) result = form.Site;
        }, body.IsFilledIn);
        await window.ShowDialog(owner);
        return result;
    }

    public async Task ShowSites(SitesViewModel sites)
    {
        var window = DialogWindow.Create("Look-up sites");
        var close = new Button { Content = "Close", IsCancel = true, HorizontalAlignment = HorizontalAlignment.Right };
        close.Click += (_, _) => window.Close();
        var list = new ScrollViewer { MaxHeight = 520, Content = new SitesView { DataContext = sites } };
        window.Content = new StackPanel { Margin = new Thickness(20), Spacing = 16, Width = 540, Children = { list, close } };
        await window.ShowDialog(owner);
    }

    private const int ThumbnailWidth = 112, ThumbnailHeight = 84;

    public async Task<bool> ConfirmPictureCleanup(IReadOnlyList<UnusedPicture> pictures, string? game)
    {
        var where = game is null ? "your games" : game;
        var one = pictures.Count == 1;
        var count = one ? "This picture" : $"These {pictures.Count} pictures";
        var message = $"{count} in {where} {(one ? "isn't" : "aren't")} used by any note, text, card or list, {DescribeSize(pictures.Sum(p => p.Bytes))} in all. Send {(one ? "it" : "them")} to the Recycle Bin?";
        var tiles = new WrapPanel { ItemSpacing = 8, LineSpacing = 8 };
        foreach (var picture in pictures) tiles.Children.Add(BuildTile(picture, showGame: game is null));
        var list = new ScrollViewer { MaxHeight = 380, Content = tiles };
        var confirmed = false;
        var window = DialogWindow.Build("Clean up unused pictures", message, list, [("Send to Recycle Bin", true), ("Cancel", false)], accepted => confirmed = accepted);
        await window.ShowDialog(owner);
        return confirmed;
    }

    public async Task<ChosenGames?> ChooseGames(string extension, IReadOnlyList<(string Folder, string Name)> games, IReadOnlyList<string>? chosen)
    {
        var every = new CheckBox { Content = "Every game", IsChecked = chosen is null };
        var boxes = games.Select(g => new CheckBox
        {
            Content = g.Name, Tag = g.Folder, Margin = new Thickness(24, 0, 0, 0),
            IsChecked = chosen?.Contains(g.Folder, StringComparer.OrdinalIgnoreCase) == true,
        }).ToList();
        void FollowEvery()
        {
            foreach (var box in boxes) box.IsEnabled = every.IsChecked != true;
        }
        every.IsCheckedChanged += (_, _) => FollowEvery();
        FollowEvery();
        var list = new StackPanel { Spacing = 4 };
        list.Children.Add(every);
        foreach (var box in boxes) list.Children.Add(box);
        var accepted = false;
        var window = DialogWindow.Build("Extension games", $"Which games does {extension} run in?", new ScrollViewer { MaxHeight = 380, Content = list },
            [("Save", true), ("Cancel", false)], ok => accepted = ok);
        await window.ShowDialog(owner);
        if (!accepted) return null;
        if (every.IsChecked == true) return new ChosenGames(null);
        return new ChosenGames(boxes.Where(b => b.IsChecked == true).Select(b => (string)b.Tag!).ToList());
    }

    public async Task<IReadOnlyList<ShareItem>?> ChooseShareParts(string title, string message, IReadOnlyList<SharePart> parts, string action)
    {
        var tree = new ShareChoiceTree(parts);
        var accepted = false;
        var window = DialogWindow.Build(title, message, tree.View, [(action, true), ("Cancel", false)], ok => accepted = ok, () => tree.Chosen.Count > 0);
        await window.ShowDialog(owner);
        return accepted ? tree.Chosen : null;
    }

    public async Task<SharedGameTarget?> ChooseSharedGameTarget(string name, IReadOnlyList<(string Folder, string Name)> games, string? picked)
    {
        var fresh = new RadioButton { Content = $"A new game called {name}", GroupName = "target", IsChecked = picked is null };
        var buttons = games.Select(g => new RadioButton
        {
            Content = $"Add to {g.Name}", Tag = g.Folder, GroupName = "target",
            IsChecked = string.Equals(g.Folder, picked, StringComparison.OrdinalIgnoreCase),
        }).ToList();
        var list = new StackPanel { Spacing = 4 };
        list.Children.Add(fresh);
        foreach (var button in buttons) list.Children.Add(button);
        var accepted = false;
        var window = DialogWindow.Build("Add a shared game", $"Where does {name} go? Adding to a game only adds what it doesn't have.", new ScrollViewer { MaxHeight = 380, Content = list },
            [("Next", true), ("Cancel", false)], ok => accepted = ok);
        await window.ShowDialog(owner);
        if (!accepted) return null;
        return new SharedGameTarget(buttons.FirstOrDefault(b => b.IsChecked == true)?.Tag as string);
    }

    /// <summary>The picture small, its file name under it, and its game's when there are several games.</summary>
    private static Control BuildTile(UnusedPicture picture, bool showGame)
    {
        var tile = new StackPanel { Width = ThumbnailWidth, Spacing = 2 };
        Bitmap? thumbnail = null;
        try { thumbnail = FilePreview.DecodePicture(File.ReadAllBytes(picture.Path), ThumbnailWidth * 2); }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException) { }   // the name still shows
        var frame = new Border { Width = ThumbnailWidth, Height = ThumbnailHeight, CornerRadius = new CornerRadius(4), ClipToBounds = true };
        frame[!Border.BackgroundProperty] = frame.GetResourceObservable("RaisedBrush").ToBinding();
        if (thumbnail is not null) frame.Child = new Image { Source = thumbnail, Stretch = Stretch.Uniform };
        tile.Children.Add(frame);
        var name = Path.GetFileName(picture.Path);
        tile.Children.Add(new TextBlock { Text = name, FontSize = 12, TextTrimming = TextTrimming.CharacterEllipsis });
        ToolTip.SetTip(tile, picture.Path);
        if (showGame) tile.Children.Add(new TextBlock { Text = picture.Game, Classes = { "hint" }, FontSize = 12, TextTrimming = TextTrimming.CharacterEllipsis });
        return tile;
    }

    private static string DescribeSize(long bytes) =>
        bytes >= 1024 * 1024 ? $"{bytes / (1024.0 * 1024):0.#} MB"
        : bytes >= 1024 ? $"{bytes / 1024.0:0} KB"
        : $"{bytes} bytes";
}
