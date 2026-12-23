using System.Globalization;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Layout;
using Avalonia.Media;
using Avalonia.Platform.Storage;
using Avalonia.VisualTree;
using Sidecar.App.Services.Pictures;
using Sidecar.App.ViewModels;
using Sidecar.App.Views;
using Sidecar.Core.Config;
using Sidecar.Core.Lists;
using Sidecar.Core.Reference;
using Sidecar.Core.Search;

namespace Sidecar.App.Services.Dialogs;

/// <summary>The form for a reference item: its title, group, tags, source and what it becomes.</summary>
public sealed class ReferenceDialog(Window owner) : IReferenceDialogs
{
    public async Task<ReferenceAnswer?> EditReference(ReferenceForm form)
    {
        var title = new TextBox { Text = form.Title, PlaceholderText = "What you'd look for" };
        var group = new AutoCompleteBox { Text = form.Group, ItemsSource = form.Groups, FilterMode = AutoCompleteFilterMode.Contains, MinimumPrefixLength = 0, PlaceholderText = "Optional, such as Maps or Builds", IsEnabled = form.CanGroup };
        var source = new TextBox { Text = form.Source ?? "", PlaceholderText = "Optional, a web address" };
        var kind = new ComboBox { ItemsSource = form.Choices.Select(DescribePaste).ToList(), SelectedIndex = 0, HorizontalAlignment = HorizontalAlignment.Stretch };
        var tagsBefore = string.Join(", ", form.Tags);
        var tags = new TextBox { Text = tagsBefore, PlaceholderText = "Optional, with commas between them" };
        var url = new TextBox { Text = form.Url ?? "", PlaceholderText = "https://" };
        var highlighted = new TextBlock { Text = "Keep: " + (form.Highlighted?.ReplaceLineEndings(" ") ?? ""), MaxLines = 3, MaxWidth = 380, TextWrapping = TextWrapping.Wrap, TextTrimming = TextTrimming.CharacterEllipsis };
        var keeps = new CheckBox { IsChecked = true, Content = highlighted };

        var rows = new List<(string, Control)> { ("Title", title), ("Group", group), ("Tags", BuildTagPicker(tags, form.AllTags)) };
        // There's only something to choose when more than one thing was copied.
        if (form.Choices.Count > 1) rows.Insert(0, ("Add it as", kind));
        if (form.HasSource) rows.Add(("Came from", source));
        if (form.Url is not null) rows.Add(("Address", url));
        if (!string.IsNullOrWhiteSpace(form.Highlighted)) rows.Add(("Highlighted", keeps));

        // A web page is its own source, so it has none to fill in.
        kind.SelectionChanged += (_, _) => source.IsEnabled = form.Choices[kind.SelectedIndex].Kind != ReferenceKind.Page;
        source.IsEnabled = form.Choices.Count == 0 || form.Choices[0].Kind != ReferenceKind.Page;

        string? FindProblem()
        {
            if (string.IsNullOrWhiteSpace(title.Text)) return "Give it a title first.";
            var sourceText = source.Text?.Trim();
            var sourceChanged = form.HasSource && source.IsEnabled && !string.IsNullOrWhiteSpace(sourceText) && sourceText != form.Source;
            if (sourceChanged && !GameLibrary.IsWebUrl(sourceText)) return "Where it came from has to be a web address, or empty.";
            var urlText = url.Text?.Trim();
            var urlChanged = form.Url is not null && urlText != form.Url;
            if (urlChanged && !GameLibrary.IsWebUrl(urlText)) return "The address has to start with http:// or https://.";
            return null;
        }

        var problem = DialogWindow.CreateProblemText();
        var body = new StackPanel { Spacing = 10, Children = { DialogWindow.BuildForm([.. rows]), problem } };
        var acceptText = form.Choices.Count > 0 ? "Add" : "OK";
        ReferenceAnswer? result = null;
        var window = DialogWindow.Build(form.Heading, DescribeReferenceForm(form), body, [(acceptText, true), ("Cancel", false)], ok =>
        {
            if (!ok) return;
            var tagsChanged = tags.Text != tagsBefore || form.Choices.Count > 0;
            result = new ReferenceAnswer(
                Math.Max(0, kind.SelectedIndex),
                title.Text ?? "",
                form.CanGroup ? TrimToNull(group.Text) : null,
                form.HasSource && source.IsEnabled ? TrimToNull(source.Text) : null)
            {
                Tags = tagsChanged ? SplitTags(tags.Text) : null,
                KeepsText = keeps.IsChecked == true,
                Url = form.Url is null ? null : url.Text?.Trim(),
            };
        }, () => DialogWindow.ShowProblem(problem, FindProblem()));
        window.Opened += (_, _) =>
        {
            title.Focus();
            title.SelectAll();
        };
        await window.ShowDialog(owner);
        return result;
    }

    /// <summary>The line under a reference form's heading.</summary>
    private static string DescribeReferenceForm(ReferenceForm form)
    {
        if (form.Note is not null) return form.Note;
        if (form.Choices.Count == 1) return DescribePaste(form.Choices[0]);
        if (form.Choices.Count > 1) return "What you copied can be added in more than one way.";
        return form.Url is null ? "Its title, group, tags and where it came from." : "Its title, group, tags and address.";
    }

    private static string DescribePaste(PasteChoice choice) => choice.Kind switch
    {
        ReferenceKind.Page => $"A web page: {choice.Url}",
        ReferenceKind.Table when CsvTable.Parse(choice.Data) is var table => $"A table with {table.Rows.Count} {(table.Rows.Count == 1 ? "row" : "rows")}, headed {string.Join(", ", table.Headings.Take(4))}",
        ReferenceKind.Picture => ImageSize.ReadSize(choice.Data) is { } size ? $"A picture, {size.Width} by {size.Height}" : "A picture",
        _ => "Text",
    };

    private static string? TrimToNull(string? text) => string.IsNullOrWhiteSpace(text) ? null : text.Trim();

    private static List<string> SplitTags(string? typed) =>
        (typed ?? "").Split(',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries).ToList();

    /// <summary>A box to type tags in, with the ones there are below it to switch on and off.</summary>
    private static Control BuildTagPicker(TextBox box, IReadOnlyList<string> allTags)
    {
        if (allTags.Count == 0) return box;
        var chips = new WrapPanel { MaxWidth = 400, HorizontalAlignment = HorizontalAlignment.Left };
        foreach (var tag in allTags)
        {
            var chip = new Button { Content = new TextBlock { Text = tag }, Margin = new Thickness(0, 0, 6, 6) };
            chip.Classes.Add("chip");
            void ShowWhetherTyped() => chip.Classes.Set("on", SplitTags(box.Text).Any(typed => Names.Same(typed, tag)));
            chip.Click += (_, _) =>
            {
                var typed = SplitTags(box.Text);
                var removed = typed.RemoveAll(other => Names.Same(other, tag));
                if (removed == 0) typed.Add(tag);
                box.Text = string.Join(", ", typed);
            };
            box.TextChanged += (_, _) => ShowWhetherTyped();
            ShowWhetherTyped();
            chips.Children.Add(chip);
        }
        return new StackPanel { Spacing = 6, Children = { box, new ScrollViewer { MaxHeight = 110, Content = chips } } };
    }
}
