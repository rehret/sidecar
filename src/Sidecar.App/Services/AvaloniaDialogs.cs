using System.Globalization;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Layout;
using Avalonia.Media;
using Avalonia.Platform.Storage;
using Avalonia.VisualTree;
using Sidecar.App.ViewModels;
using Sidecar.App.Views;
using Sidecar.Core.Config;
using Sidecar.Core.Lists;
using Sidecar.Core.Reference;
using Sidecar.Core.Search;

namespace Sidecar.App.Services;

/// <summary>Small modal windows built in code; Avalonia has no built-in message box.</summary>
public sealed class AvaloniaDialogs(Window owner) : IDialogs
{
    private static readonly (string Text, bool Accepts)[] OkOrCancel = [("OK", true), ("Cancel", false)];

    public async Task<string?> AskText(string title, string prompt, string initial = "")
    {
        var box = new TextBox { Text = initial, MinWidth = 320 };
        string? result = null;
        var window = BuildDialog(title, prompt, box, OkOrCancel, ok => { if (ok) result = box.Text; });
        window.Opened += (_, _) =>
        {
            box.Focus();
            box.SelectAll();
        };
        box.KeyDown += (_, e) =>
        {
            if (e.Key != Avalonia.Input.Key.Enter) return;
            result = box.Text;
            window.Close();
        };
        await window.ShowDialog(owner);
        return string.IsNullOrWhiteSpace(result) ? null : result.Trim();
    }

    public async Task<string?> EditText(string title, string prompt, string initial, int lines = 8)
    {
        var box = new TextBox { Text = initial, MinWidth = 420, AcceptsReturn = lines > 1, TextWrapping = TextWrapping.Wrap };
        if (lines > 1) box.Height = lines * 22;
        string? result = null;
        var window = BuildDialog(title, prompt, box, OkOrCancel, ok => { if (ok) result = box.Text ?? ""; });
        window.Opened += (_, _) =>
        {
            box.Focus();
            box.CaretIndex = initial.Length;
        };
        await window.ShowDialog(owner);
        return result;
    }

    public async Task<ListLink?> EditLink(string to, ListLink? link = null)
    {
        var title = new TextBox { Text = link?.Title ?? "", PlaceholderText = "Optional" };
        var url = new TextBox { Text = link?.Url ?? "", PlaceholderText = "https://" };
        ListLink? result = null;
        var heading = link is null ? "Add link" : "Edit link";
        var form = BuildForm(("Address", url), ("Title", title));
        var window = BuildDialog(heading, $"A web page for \"{to}\".", form, OkOrCancel, ok =>
        {
            if (ok && !string.IsNullOrWhiteSpace(url.Text)) result = new ListLink(title.Text?.Trim(), url.Text.Trim());
        });
        window.Opened += (_, _) =>
        {
            (link is null ? url : title).Focus();
            title.SelectAll();   // page titles are long; typing replaces this one
        };
        await window.ShowDialog(owner);
        return result;
    }

    public async Task<GroupChoice?> GroupGoals(IReadOnlyList<string> groupable, IReadOnlyList<string> goalTitles, string goal)
    {
        var name = new AutoCompleteBox { Text = goal, ItemsSource = goalTitles, FilterMode = AutoCompleteFilterMode.Contains, PlaceholderText = "Unlock the last area" };
        var ticks = groupable.Select(title => new CheckBox { Content = new TextBlock { Text = title, TextWrapping = TextWrapping.Wrap } }).ToList();
        var rows = new StackPanel();
        foreach (var tick in ticks) rows.Children.Add(tick);
        var body = new StackPanel { Spacing = 12 };
        body.Children.Add(BuildForm(("Goal", name)));
        body.Children.Add(new ScrollViewer { Content = rows, MaxHeight = 320 });
        GroupChoice? result = null;
        const string message = "The entries you tick become what the goal needs, with their links. Name a new goal, or one that's already in this list.";
        var window = BuildDialog("Group entries under a goal", message, body, [("Group", true), ("Cancel", false)], ok =>
        {
            if (!ok) return;
            var ticked = groupable.Where((_, index) => ticks[index].IsChecked == true).ToList();
            result = new GroupChoice(ticked, name.Text ?? "");
        });
        window.Opened += (_, _) => name.Focus();
        await window.ShowDialog(owner);
        return result;
    }

    public async Task<(string Happened, string Next)?> EditJournal(string happened, string next, string? problem = null)
    {
        TextBox CreateBox(string text, int lines) => new() { Text = text, AcceptsReturn = true, TextWrapping = TextWrapping.Wrap, Height = lines * 22, MaxWidth = 440 };
        var happenedBox = CreateBox(happened, 6);
        var nextBox = CreateBox(next, 3);
        (string, string)? result = null;
        var form = BuildForm(("Happened", happenedBox), ("Next", nextBox));
        var window = BuildDialog("Edit entry", problem ?? "What happened, and what was next.", form, OkOrCancel, ok =>
        {
            if (ok) result = (happenedBox.Text ?? "", nextBox.Text ?? "");
        });
        window.Opened += (_, _) =>
        {
            happenedBox.Focus();
            happenedBox.CaretIndex = happened.Length;
        };
        await window.ShowDialog(owner);
        return result;
    }

    public async Task<bool> Confirm(string title, string message, string confirmText)
    {
        var confirmed = false;
        await BuildDialog(title, message, null, [(confirmText, true), ("Cancel", false)], accepted => confirmed = accepted).ShowDialog(owner);
        return confirmed;
    }

    public async Task<int> Choose(string title, string message, params string[] options)
    {
        var chosen = -1;
        var window = CreateWindow(title);
        var row = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 8, HorizontalAlignment = HorizontalAlignment.Right };
        for (var index = 0; index < options.Length; index++)
        {
            var optionIndex = index;
            var button = new Button { Content = options[index] };
            if (index == 0) button.Classes.Add("accent");
            button.Click += (_, _) =>
            {
                chosen = optionIndex;
                window.Close();
            };
            row.Children.Add(button);
        }
        window.Content = StackDialogContent(message, null, row);
        await window.ShowDialog(owner);
        return chosen;
    }

    public Task Inform(string title, string message) =>
        BuildDialog(title, message, null, [("OK", true)], _ => { }).ShowDialog(owner);

    /// <summary>One of the options to pick from. Two can read the same.</summary>
    private sealed record PickOption(int Index, string Text)
    {
        public override string ToString() => Text;
    }

    public async Task<int?> Pick(string title, string message, IReadOnlyList<string> options)
    {
        var all = options.Select((text, index) => new PickOption(index, text)).ToList();
        var filter = new TextBox { PlaceholderText = "Find" };
        var list = new ListBox { ItemsSource = all, MinWidth = 420, MaxHeight = 340, MinHeight = 120 };
        filter.TextChanged += (_, _) =>
        {
            var words = SearchIndex.WordsIn(filter.Text ?? "");
            list.ItemsSource = all.Where(option => words.All(word => SearchIndex.PlaceOf(word, option.Text) >= 0)).ToList();
            list.SelectedIndex = 0;
        };
        int? result = null;
        var body = new StackPanel { Spacing = 8, Children = { filter, list } };
        var window = BuildDialog(title, message, body, OkOrCancel, ok =>
        {
            if (ok) result = ((PickOption)list.SelectedItem!).Index;
        }, () => list.SelectedItem is not null);
        list.DoubleTapped += (_, e) =>
        {
            if (list.SelectedItem is not PickOption picked) return;
            // Only a double tap on an item picks it.
            if (e.Source is not Visual tapped || tapped.FindAncestorOfType<ListBoxItem>(includeSelf: true) is null) return;
            result = picked.Index;
            window.Close();
        };
        window.Opened += (_, _) => filter.Focus();
        await window.ShowDialog(owner);
        return result;
    }

    public async Task<PageConfig?> EditPage(PageConfig? page, bool adding = false)
    {
        var title = new TextBox { Text = page?.Title ?? "", PlaceholderText = "Fextralife wiki" };
        var url = new TextBox { Text = page?.Url ?? "", PlaceholderText = "https://" };
        var isCard = page is { Card: not null, Url: "" };   // it has no address to change
        var form = isCard ? BuildForm(("Title", title)) : BuildForm(("Title", title), ("Address", url));
        var heading = adding || page is null ? "Add page" : "Edit page";
        var message = isCard ? "What the sidebar calls this card from Reference." : "A web page to open inside Sidecar.";
        PageConfig? result = null;
        var window = BuildDialog(heading, message, form, OkOrCancel, ok =>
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
        var form = BuildForm(("Name", name), ("Program", pathRow), ("Arguments", arguments), ("", autostart));
        AppConfig? result = null;
        var window = BuildDialog(app is null ? "Add app" : "Edit app", "A program Sidecar can start for this game.", form, OkOrCancel, ok =>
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

    public async Task<string?> PickFolder(string title)
    {
        var folders = await owner.StorageProvider.OpenFolderPickerAsync(new FolderPickerOpenOptions { Title = title, AllowMultiple = false });
        return folders.FirstOrDefault()?.TryGetLocalPath();
    }

    public async Task<string?> PickPicture(string title, bool orProgram = false)
    {
        var fileType = orProgram ? PicturesAndPrograms : FilePickerFileTypes.ImageAll;
        var files = await owner.StorageProvider.OpenFilePickerAsync(new FilePickerOpenOptions { Title = title, AllowMultiple = false, FileTypeFilter = [fileType] });
        return files.FirstOrDefault()?.TryGetLocalPath();
    }

    private static FilePickerFileType PicturesAndPrograms =>
        new("Pictures and programs") { Patterns = [.. FilePickerFileTypes.ImageAll.Patterns ?? [], "*.ico", "*.exe"] };

    public async Task<IReadOnlyList<string>> PickReferenceFiles(string title, bool several)
    {
        var fileType = new FilePickerFileType("Pictures, tables and text") { Patterns = [.. FilePickerFileTypes.ImageAll.Patterns ?? [], "*.csv", "*.md", "*.txt"] };
        var files = await owner.StorageProvider.OpenFilePickerAsync(new FilePickerOpenOptions { Title = title, AllowMultiple = several, FileTypeFilter = [fileType] });
        return files.Select(file => file.TryGetLocalPath()).OfType<string>().ToList();
    }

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

        var problem = CreateProblemText();
        var body = new StackPanel { Spacing = 10, Children = { BuildForm([.. rows]), problem } };
        var acceptText = form.Choices.Count > 0 ? "Add" : "OK";
        ReferenceAnswer? result = null;
        var window = BuildDialog(form.Heading, DescribeReferenceForm(form), body, [(acceptText, true), ("Cancel", false)], ok =>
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
        }, () => ShowProblem(problem, FindProblem()));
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

    public async Task<StartAnswer?> StartGoal(StartForm form)
    {
        var title = new TextBox { Text = form.Title };
        var lookup = new TextBox { Text = form.Lookup };
        var list = new ComboBox { ItemsSource = form.Lists.Select(goalList => goalList.Name).Append("A new list").ToList(), SelectedIndex = 0, HorizontalAlignment = HorizontalAlignment.Stretch };
        var name = new TextBox { Text = "Goals", PlaceholderText = "What the list is called" };
        var rows = new List<(string, Control)> { ("Title", title) };
        if (form.AsksLookup) rows.Add(("Look up as", lookup));
        if (form.Lists.Count > 0) rows.Add(("List", list));
        rows.Add((form.Lists.Count > 0 ? "" : "New list", name));

        // The name box shows when there are no lists yet, or "A new list" is picked.
        void ShowName() => name.IsVisible = form.Lists.Count == 0 || list.SelectedIndex == form.Lists.Count;
        list.SelectionChanged += (_, _) => ShowName();
        ShowName();

        bool IsFilledIn()
        {
            if (string.IsNullOrWhiteSpace(title.Text)) return false;
            return !name.IsVisible || !string.IsNullOrWhiteSpace(name.Text);
        }

        const string message = "It becomes a goal in a list, where you keep what it needs. The card stays here and shows how far along it is.";
        StartAnswer? result = null;
        var window = BuildDialog("Start working on this", message, BuildForm([.. rows]), [("Start", true), ("Cancel", false)], ok =>
        {
            if (!ok) return;
            var isNewList = name.IsVisible;
            result = new StartAnswer(
                title.Text!,
                form.AsksLookup ? lookup.Text : null,
                isNewList ? null : form.Lists[list.SelectedIndex].File,
                isNewList ? name.Text : null);
        }, IsFilledIn);
        window.Opened += (_, _) =>
        {
            title.Focus();
            title.SelectAll();
        };
        await window.ShowDialog(owner);
        return result;
    }

    public async Task<RequirementChange?> EditNeed(RequirementChange need)
    {
        var name = new TextBox { Text = need.Name };
        var amount = new TextBox { Text = need.Amount?.ToString() ?? "", PlaceholderText = "Optional" };
        var kept = new RadioButton { Content = "I keep it, one covers every goal", IsChecked = !need.Consumed };
        var usedUp = new RadioButton { Content = "It gets used up, each goal needs its own", IsChecked = need.Consumed };
        var part = new CheckBox { Content = "Only for this goal", IsChecked = need.GoalSpecific };
        var nice = new CheckBox { Content = "Nice to have, the goal can be finished without it", IsChecked = need.Optional };
        var problem = CreateProblemText();
        int? typedAmount = null;

        string? FindProblem()
        {
            typedAmount = ParseAmount(amount.Text);
            if (string.IsNullOrWhiteSpace(name.Text)) return "Give it a name first.";
            if (!string.IsNullOrWhiteSpace(amount.Text) && typedAmount is null) return "The amount has to be a whole number, 1 or more.";
            return null;
        }

        var form = BuildForm(("Name", name), ("Amount", amount), ("Kind", new StackPanel { Children = { kept, usedUp } }), ("", part), ("", nice));
        var body = new StackPanel { Spacing = 10, Children = { form, problem } };
        const string message = "Keeping it or using it up is the same for every goal that needs it, unless it's only for this one.";
        RequirementChange? result = null;
        var window = BuildDialog("Edit need", message, body, OkOrCancel, ok =>
        {
            if (ok) result = new RequirementChange(name.Text!.Trim(), typedAmount, usedUp.IsChecked == true, part.IsChecked == true, nice.IsChecked == true);
        }, () => ShowProblem(problem, FindProblem()));
        window.Opened += (_, _) =>
        {
            name.Focus();
            name.SelectAll();
        };
        await window.ShowDialog(owner);
        return result;
    }

    /// <summary>A whole number of 1 or more, or null when the text is empty or isn't one.</summary>
    private static int? ParseAmount(string? text)
    {
        if (string.IsNullOrWhiteSpace(text)) return null;
        const NumberStyles styles = NumberStyles.AllowLeadingWhite | NumberStyles.AllowTrailingWhite | NumberStyles.AllowThousands;
        if (!int.TryParse(text, styles, CultureInfo.CurrentCulture, out var amount)) return null;
        return amount > 0 ? amount : null;
    }

    public async Task<GoalAnswer?> EditGoal(GoalAnswer goal)
    {
        var title = new TextBox { Text = goal.Title };
        var lookup = new TextBox { Text = goal.Lookup, PlaceholderText = "Optional, the title when empty" };
        const string message = "Its title, and the name to look it up by when the sites call it something else.";
        GoalAnswer? result = null;
        var window = BuildDialog("Edit goal", message, BuildForm(("Title", title), ("Look up as", lookup)), OkOrCancel, ok =>
        {
            if (ok) result = new GoalAnswer(title.Text!.Trim(), lookup.Text?.Trim() ?? "");
        }, () => !string.IsNullOrWhiteSpace(title.Text));
        window.Opened += (_, _) =>
        {
            title.Focus();
            title.SelectAll();
        };
        await window.ShowDialog(owner);
        return result;
    }

    public async Task<LookupConfig?> EditSite(SiteFormViewModel form)
    {
        LookupConfig? result = null;
        var body = new SiteForm { DataContext = form };
        const string message = "A site with a page for each thing, such as a wiki. Every goal and need gets a link to it, found by its name.";
        var buttons = new[] { (form.IsNew ? "Add" : "OK", true), ("Cancel", false) };
        var window = BuildDialog(form.IsNew ? "Add site" : "Edit site", message, body, buttons, ok =>
        {
            if (ok) result = form.Site;
        }, body.IsFilledIn);
        await window.ShowDialog(owner);
        return result;
    }

    public async Task ShowSites(SitesViewModel sites)
    {
        var window = CreateWindow("Look-up sites");
        var close = new Button { Content = "Close", IsCancel = true, HorizontalAlignment = HorizontalAlignment.Right };
        close.Click += (_, _) => window.Close();
        var list = new ScrollViewer { MaxHeight = 520, Content = new SitesView { DataContext = sites } };
        window.Content = new StackPanel { Margin = new Thickness(20), Spacing = 16, Width = 540, Children = { list, close } };
        await window.ShowDialog(owner);
    }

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

    /// <summary>The red line that says what's wrong with a form, hidden until there is something.</summary>
    private static TextBlock CreateProblemText()
    {
        var problem = new TextBlock { TextWrapping = TextWrapping.Wrap, IsVisible = false };
        problem[!TextBlock.ForegroundProperty] = problem.GetResourceObservable("DangerTextBrush").ToBinding();
        return problem;
    }

    /// <summary>Shows what's wrong, or hides the line when nothing is. True when nothing is.</summary>
    private static bool ShowProblem(TextBlock problemText, string? problem)
    {
        problemText.Text = problem;
        problemText.IsVisible = problem is not null;
        return problem is null;
    }

    /// <summary>Labels on the left, fields on the right, one row each.</summary>
    private static Control BuildForm(params (string Label, Control Field)[] rows)
    {
        var grid = new Grid { ColumnDefinitions = new ColumnDefinitions("Auto,*"), MinWidth = 460, RowSpacing = 8, ColumnSpacing = 8 };
        for (var index = 0; index < rows.Length; index++)
        {
            grid.RowDefinitions.Add(new RowDefinition(GridLength.Auto));
            var label = new TextBlock { Text = rows[index].Label, VerticalAlignment = VerticalAlignment.Center };
            Grid.SetRow(label, index);
            Grid.SetRow(rows[index].Field, index);
            Grid.SetColumn(rows[index].Field, 1);
            grid.Children.Add(label);
            grid.Children.Add(rows[index].Field);
        }
        return grid;
    }

    /// <summary>
    /// A dialog with a message, an optional body and a row of buttons. Each button closes it and gives
    /// <paramref name="done"/> whether it accepts; an accepting button waits until <paramref name="isFilledIn"/> agrees.
    /// </summary>
    private static Window BuildDialog(string title, string message, Control? body, (string Text, bool Accepts)[] buttons, Action<bool> done, Func<bool>? isFilledIn = null)
    {
        var window = CreateWindow(title);
        var row = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 8, HorizontalAlignment = HorizontalAlignment.Right };
        foreach (var (text, accepts) in buttons)
        {
            var button = new Button { Content = text, IsDefault = accepts, IsCancel = !accepts };
            if (accepts) button.Classes.Add("accent");
            button.Click += (_, _) =>
            {
                if (accepts && isFilledIn?.Invoke() == false) return;   // the form says what's missing
                done(accepts);
                window.Close();
            };
            row.Children.Add(button);
        }
        window.Content = StackDialogContent(message, body, row);
        return window;
    }

    private static Window CreateWindow(string title)
    {
        var window = new Window { Title = title, SizeToContent = SizeToContent.WidthAndHeight, CanResize = false, ShowInTaskbar = false, WindowStartupLocation = WindowStartupLocation.CenterOwner };
        WindowFrame.MatchTitleBar(window);
        return window;
    }

    /// <summary>The message, then the body, then the buttons, top to bottom.</summary>
    private static Control StackDialogContent(string message, Control? body, Control buttons)
    {
        var panel = new StackPanel { Margin = new Thickness(20), Spacing = 16, MaxWidth = 540 };
        panel.Children.Add(new TextBlock { Text = message, TextWrapping = TextWrapping.Wrap });
        if (body is not null) panel.Children.Add(body);
        panel.Children.Add(buttons);
        return panel;
    }
}
