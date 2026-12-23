using System.Globalization;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Layout;
using Avalonia.Media;
using Avalonia.Platform.Storage;
using Avalonia.VisualTree;
using Sidecar.App.ViewModels.Settings;
using Sidecar.App.Views.Settings;
using Sidecar.Core.Config;
using Sidecar.Core.Lists;
using Sidecar.Core.Reference;
using Sidecar.Core.Search;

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
}
