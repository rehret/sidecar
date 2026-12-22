using Avalonia;
using Avalonia.Controls;
using Avalonia.Layout;
using Avalonia.Platform.Storage;
using Sidecar.App.ViewModels;
using Sidecar.App.Views;
using Sidecar.Core.Config;
using Sidecar.Core.Lists;
using Sidecar.Core.Reference;

namespace Sidecar.App.Services;

/// <summary>The questions view models ask the user. An interface so view models don't touch windows.</summary>
public interface IDialogs
{
    Task<string?> AskText(string title, string prompt, string initial = "");
    /// <summary>Like AskText, but an empty answer is an answer; null means it was cancelled.</summary>
    Task<string?> EditText(string title, string prompt, string initial, int lines = 8);
    Task<bool> Confirm(string title, string message, string confirmText);
    /// <summary>Returns the index of the chosen option, or -1 when the dialog is closed.</summary>
    Task<int> Choose(string title, string message, params string[] options);
    Task Inform(string title, string message);
    /// <summary>Has one picked from a list that can be long. Null when the dialog is closed.</summary>
    Task<int?> Pick(string title, string message, IReadOnlyList<string> options);
    Task<PageConfig?> EditPage(PageConfig? page, bool adding = false);
    Task<AppConfig?> EditApp(AppConfig? app);
    /// <summary>Asks for a link: a new one, or changes to the one given.</summary>
    Task<ListLink?> EditLink(string to, ListLink? link = null);
    /// <summary>Asks which entries become needs of one goal. Goals are the entries there are already.</summary>
    Task<GroupChoice?> GroupGoals(IReadOnlyList<string> entries, IReadOnlyList<string> goals, string goal);
    /// <summary>Asks for changes to a journal entry, saying why the last try failed, if it did.</summary>
    Task<(string Happened, string Next)?> EditJournal(string happened, string next, string? problem = null);
    Task<string?> PickFolder(string title);
    Task<string?> PickPicture(string title, bool orProgram = false);
    /// <summary>Asks for a reference item's title, group and source, and what it becomes when there's a choice.</summary>
    Task<ReferenceAnswer?> EditReference(ReferenceForm form);
    /// <summary>Asks what to call a goal, how to look it up and which list it goes in.</summary>
    Task<StartAnswer?> StartGoal(StartForm form);
    /// <summary>Asks what a need should be.</summary>
    Task<RequirementChange?> EditNeed(RequirementChange need);
    /// <summary>Asks for a goal's title and the name it's looked up by.</summary>
    Task<GoalAnswer?> EditGoal(GoalAnswer goal);
    /// <summary>Asks for a look-up site.</summary>
    Task<LookupConfig?> EditSite(SiteFormViewModel form);
    /// <summary>Shows the look-up sites, to change them there.</summary>
    Task ShowSites(SitesViewModel sites);
    /// <summary>Asks for pictures, tables or texts.</summary>
    Task<IReadOnlyList<string>> PickReferenceFiles(string title, bool several);
}

/// <summary>Small modal windows built in code; Avalonia has no built-in message box.</summary>
public sealed class AvaloniaDialogs(Window owner) : IDialogs
{
    public async Task<string?> AskText(string title, string prompt, string initial = "")
    {
        var box = new TextBox { Text = initial, MinWidth = 320 };
        string? result = null;
        var window = Build(title, prompt, box, [("OK", true), ("Cancel", false)], ok => { if (ok) result = box.Text; });
        window.Opened += (_, _) => { box.Focus(); box.SelectAll(); };
        box.KeyDown += (_, e) => { if (e.Key == Avalonia.Input.Key.Enter) { result = box.Text; window.Close(); } };
        await window.ShowDialog(owner);
        return string.IsNullOrWhiteSpace(result) ? null : result.Trim();
    }

    public async Task<string?> EditText(string title, string prompt, string initial, int lines = 8)
    {
        var box = new TextBox { Text = initial, MinWidth = 420, AcceptsReturn = lines > 1, TextWrapping = Avalonia.Media.TextWrapping.Wrap };
        if (lines > 1) box.Height = lines * 22;
        string? result = null;
        var window = Build(title, prompt, box, [("OK", true), ("Cancel", false)], ok => { if (ok) result = box.Text ?? ""; });
        window.Opened += (_, _) => { box.Focus(); box.CaretIndex = initial.Length; };
        await window.ShowDialog(owner);
        return result;
    }

    public async Task<ListLink?> EditLink(string to, ListLink? link = null)
    {
        var title = new TextBox { Text = link?.Title ?? "", PlaceholderText = "Optional" };
        var url = new TextBox { Text = link?.Url ?? "", PlaceholderText = "https://" };
        ListLink? result = null;
        var window = Build(link is null ? "Add link" : "Edit link", $"A web page for \"{to}\".", Form(("Address", url), ("Title", title)), [("OK", true), ("Cancel", false)],
            ok => { if (ok && !string.IsNullOrWhiteSpace(url.Text)) result = new ListLink(title.Text?.Trim(), url.Text.Trim()); });
        window.Opened += (_, _) =>
        {
            (link is null ? url : title).Focus();
            title.SelectAll();   // page titles are long; typing replaces this one
        };
        await window.ShowDialog(owner);
        return result;
    }

    public async Task<GroupChoice?> GroupGoals(IReadOnlyList<string> entries, IReadOnlyList<string> goals, string goal)
    {
        var name = new AutoCompleteBox { Text = goal, ItemsSource = goals, FilterMode = AutoCompleteFilterMode.Contains, PlaceholderText = "Unlock the last area" };
        var ticks = entries.Select(e => new CheckBox { Content = new TextBlock { Text = e, TextWrapping = Avalonia.Media.TextWrapping.Wrap } }).ToList();
        var rows = new StackPanel();
        foreach (var tick in ticks) rows.Children.Add(tick);
        var body = new StackPanel { Spacing = 12 };
        body.Children.Add(Form(("Goal", name)));
        body.Children.Add(new ScrollViewer { Content = rows, MaxHeight = 320 });
        GroupChoice? result = null;
        var window = Build("Group entries under a goal", "The entries you tick become what the goal needs, with their links. Name a new goal, or one that's already in this list.",
            body, [("Group", true), ("Cancel", false)], ok =>
        {
            if (ok) result = new GroupChoice(entries.Where((_, i) => ticks[i].IsChecked == true).ToList(), name.Text ?? "");
        });
        window.Opened += (_, _) => name.Focus();
        await window.ShowDialog(owner);
        return result;
    }

    public async Task<(string Happened, string Next)?> EditJournal(string happened, string next, string? problem = null)
    {
        TextBox Box(string text, int lines) => new() { Text = text, AcceptsReturn = true, TextWrapping = Avalonia.Media.TextWrapping.Wrap, Height = lines * 22, MaxWidth = 440 };
        var (first, second) = (Box(happened, 6), Box(next, 3));
        (string, string)? result = null;
        var window = Build("Edit entry", problem ?? "What happened, and what was next.", Form(("Happened", first), ("Next", second)), [("OK", true), ("Cancel", false)],
            ok => { if (ok) result = (first.Text ?? "", second.Text ?? ""); });
        window.Opened += (_, _) => { first.Focus(); first.CaretIndex = happened.Length; };
        await window.ShowDialog(owner);
        return result;
    }

    public async Task<bool> Confirm(string title, string message, string confirmText)
    {
        var confirmed = false;
        await Build(title, message, null, [(confirmText, true), ("Cancel", false)], v => confirmed = v).ShowDialog(owner);
        return confirmed;
    }

    public async Task<int> Choose(string title, string message, params string[] options)
    {
        var chosen = -1;
        var buttons = options.Select((o, i) => (o, i)).ToList();
        var window = NewWindow(title);
        var row = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 8, HorizontalAlignment = HorizontalAlignment.Right };
        foreach (var (text, i) in buttons)
        {
            var b = new Button { Content = text };
            if (i == 0) b.Classes.Add("accent");
            b.Click += (_, _) => { chosen = i; window.Close(); };
            row.Children.Add(b);
        }
        window.Content = Layout(message, null, row);
        await window.ShowDialog(owner);
        return chosen;
    }

    /// <summary>One of the options to pick from. Two can read the same.</summary>
    private sealed record PickOption(int At, string Text)
    {
        public override string ToString() => Text;
    }

    public async Task<int?> Pick(string title, string message, IReadOnlyList<string> options)
    {
        var all = options.Select((o, i) => new PickOption(i, o)).ToList();
        var filter = new TextBox { PlaceholderText = "Find" };
        var list = new ListBox { ItemsSource = all, MinWidth = 420, MaxHeight = 340, MinHeight = 120 };
        filter.TextChanged += (_, _) =>
        {
            var words = Core.Search.SearchIndex.WordsIn(filter.Text ?? "");
            list.ItemsSource = all.Where(o => words.All(w => Core.Search.SearchIndex.PlaceOf(w, o.Text) >= 0)).ToList();
            list.SelectedIndex = 0;
        };
        int? result = null;
        var window = Build(title, message, new StackPanel { Spacing = 8, Children = { filter, list } }, [("OK", true), ("Cancel", false)], ok => { if (ok) result = ((PickOption)list.SelectedItem!).At; }, () => list.SelectedItem is not null);
        list.DoubleTapped += (_, e) =>
        {
            if (list.SelectedItem is not PickOption picked || e.Source is not Avalonia.Visual at || Avalonia.VisualTree.VisualExtensions.FindAncestorOfType<ListBoxItem>(at, includeSelf: true) is null) return;
            result = picked.At;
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
        var form = isCard ? Form(("Title", title)) : Form(("Title", title), ("Address", url));
        PageConfig? result = null;
        var window = Build(adding || page is null ? "Add page" : "Edit page", isCard ? "What the sidebar calls this card from Reference." : "A web page to open inside Sidecar.", form, [("OK", true), ("Cancel", false)], ok =>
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
        var args = new TextBox { Text = string.Join("\n", app?.Args ?? []), AcceptsReturn = true, Height = 80, PlaceholderText = "One argument per line" };
        var autostart = new CheckBox { Content = "Start when the game is picked", IsChecked = app?.Autostart ?? false };
        var form = Form(("Name", name), ("Program", pathRow), ("Arguments", args), ("", autostart));
        AppConfig? result = null;
        var window = Build(app is null ? "Add app" : "Edit app", "A program Sidecar can start for this game.", form, [("OK", true), ("Cancel", false)], ok =>
        {
            if (!ok) return;
            result = new AppConfig
            {
                Name = name.Text?.Trim() ?? "",
                Path = path.Text?.Trim() ?? "",
                Args = (args.Text ?? "").Split('\n').Select(a => a.TrimEnd('\r')).Where(a => a.Length > 0).ToList(),
                Autostart = autostart.IsChecked == true,
            };
        });
        browse.Click += async (_, _) =>
        {
            var files = await window.StorageProvider.OpenFilePickerAsync(new FilePickerOpenOptions { Title = "Pick a program", AllowMultiple = false });
            if (files.FirstOrDefault()?.TryGetLocalPath() is { } picked)
            {
                path.Text = picked;
                if (string.IsNullOrWhiteSpace(name.Text)) name.Text = System.IO.Path.GetFileNameWithoutExtension(picked);
            }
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
        var kind = orProgram ? new FilePickerFileType("Pictures and programs") { Patterns = [.. FilePickerFileTypes.ImageAll.Patterns ?? [], "*.ico", "*.exe"] } : FilePickerFileTypes.ImageAll;
        var files = await owner.StorageProvider.OpenFilePickerAsync(new FilePickerOpenOptions { Title = title, AllowMultiple = false, FileTypeFilter = [kind] });
        return files.FirstOrDefault()?.TryGetLocalPath();
    }

    public async Task<ReferenceAnswer?> EditReference(ReferenceForm form)
    {
        var title = new TextBox { Text = form.Title, PlaceholderText = "What you'd look for" };
        var group = new AutoCompleteBox { Text = form.Group, ItemsSource = form.Groups, FilterMode = AutoCompleteFilterMode.Contains, MinimumPrefixLength = 0, PlaceholderText = "Optional, such as Maps or Builds", IsEnabled = form.CanGroup };
        var source = new TextBox { Text = form.Source ?? "", PlaceholderText = "Optional, a web address" };
        var kind = new ComboBox { ItemsSource = form.Choices.Select(Describe).ToList(), SelectedIndex = 0, HorizontalAlignment = HorizontalAlignment.Stretch };
        var tagsBefore = string.Join(", ", form.Tags);
        var tags = new TextBox { Text = tagsBefore, PlaceholderText = "Optional, with commas between them" };
        var rows = new List<(string, Control)> { ("Title", title), ("Group", group), ("Tags", TagPicker(tags, form.AllTags)) };
        // There's only something to choose when more than one thing was copied.
        if (form.Choices.Count > 1) rows.Insert(0, ("Add it as", kind));
        if (form.HasSource) rows.Add(("Came from", source));
        var url = new TextBox { Text = form.Url ?? "", PlaceholderText = "https://" };
        if (form.Url is not null) rows.Add(("Address", url));
        var keeps = new CheckBox { IsChecked = true, Content = new TextBlock { Text = "Keep: " + (form.Highlighted?.ReplaceLineEndings(" ") ?? ""), MaxLines = 3, MaxWidth = 380, TextWrapping = Avalonia.Media.TextWrapping.Wrap, TextTrimming = Avalonia.Media.TextTrimming.CharacterEllipsis } };
        if (!string.IsNullOrWhiteSpace(form.Highlighted)) rows.Add(("Highlighted", keeps));
        kind.SelectionChanged += (_, _) => source.IsEnabled = form.Choices[kind.SelectedIndex].Kind != ReferenceKind.Page;
        source.IsEnabled = form.Choices.Count == 0 || form.Choices[0].Kind != ReferenceKind.Page;

        var problem = Problem();
        bool IsFilledIn()
        {
            var isFile = form.HasSource && source.IsEnabled;
            var wrong = string.IsNullOrWhiteSpace(title.Text) ? "Give it a title first."
                : isFile && !string.IsNullOrWhiteSpace(source.Text) && source.Text.Trim() != form.Source && !GameLibrary.IsWebUrl(source.Text.Trim()) ? "Where it came from has to be a web address, or empty."
                : form.Url is not null && url.Text?.Trim() != form.Url && !GameLibrary.IsWebUrl(url.Text?.Trim()) ? "The address has to start with http:// or https://." : null;
            problem.Text = wrong;
            problem.IsVisible = wrong is not null;
            return wrong is null;
        }

        ReferenceAnswer? result = null;
        var message = form.Note ?? (form.Choices.Count == 1 ? Describe(form.Choices[0]) : form.Choices.Count == 0 ? form.Url is null ? "Its title, group, tags and where it came from." : "Its title, group, tags and address." : "What you copied can be added in more than one way.");
        var window = Build(form.Heading, message, new StackPanel { Spacing = 10, Children = { Form([.. rows]), problem } }, [(form.Choices.Count > 0 ? "Add" : "OK", true), ("Cancel", false)], ok =>
        {
            if (!ok) return;
            string? Filled(string? text) => string.IsNullOrWhiteSpace(text) ? null : text.Trim();
            result = new ReferenceAnswer(Math.Max(0, kind.SelectedIndex), title.Text ?? "", form.CanGroup ? Filled(group.Text) : null, form.HasSource && source.IsEnabled ? Filled(source.Text) : null) { Tags = tags.Text == tagsBefore && form.Choices.Count == 0 ? null : TagList(tags.Text), KeepsText = keeps.IsChecked == true, Url = form.Url is null ? null : url.Text?.Trim() };
        }, IsFilledIn);
        window.Opened += (_, _) => { title.Focus(); title.SelectAll(); };
        await window.ShowDialog(owner);
        return result;
    }

    public async Task<StartAnswer?> StartGoal(StartForm form)
    {
        var title = new TextBox { Text = form.Title };
        var lookup = new TextBox { Text = form.Lookup };
        var list = new ComboBox { ItemsSource = form.Lists.Select(l => l.Name).Append("A new list").ToList(), SelectedIndex = 0, HorizontalAlignment = HorizontalAlignment.Stretch };
        var name = new TextBox { Text = "Goals", PlaceholderText = "What the list is called" };
        var rows = new List<(string, Control)> { ("Title", title) };
        if (form.AsksLookup) rows.Add(("Look up as", lookup));
        if (form.Lists.Count > 0) rows.Add(("List", list));
        rows.Add((form.Lists.Count > 0 ? "" : "New list", name));
        void ShowName() => name.IsVisible = form.Lists.Count == 0 || list.SelectedIndex == form.Lists.Count;
        list.SelectionChanged += (_, _) => ShowName();
        ShowName();
        StartAnswer? result = null;
        var window = Build("Start working on this", "It becomes a goal in a list, where you keep what it needs. The card stays here and shows how far along it is.", Form([.. rows]), [("Start", true), ("Cancel", false)], ok =>
        {
            if (ok) result = new StartAnswer(title.Text!, form.AsksLookup ? lookup.Text : null, name.IsVisible ? null : form.Lists[list.SelectedIndex].File, name.IsVisible ? name.Text : null);
        }, () => !string.IsNullOrWhiteSpace(title.Text) && (!name.IsVisible || !string.IsNullOrWhiteSpace(name.Text)));
        window.Opened += (_, _) => { title.Focus(); title.SelectAll(); };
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
        var problem = Problem();
        int? typed = null;
        bool IsFilledIn()
        {
            typed = null;
            var wrong = string.IsNullOrWhiteSpace(name.Text) ? "Give it a name first." : null;
            if (!string.IsNullOrWhiteSpace(amount.Text))
            {
                if (int.TryParse(amount.Text, System.Globalization.NumberStyles.AllowLeadingWhite | System.Globalization.NumberStyles.AllowTrailingWhite | System.Globalization.NumberStyles.AllowThousands, System.Globalization.CultureInfo.CurrentCulture, out var count) && count > 0) typed = count;
                else wrong ??= "The amount has to be a whole number, 1 or more.";
            }
            problem.Text = wrong;
            problem.IsVisible = wrong is not null;
            return wrong is null;
        }
        RequirementChange? result = null;
        var form = Form(("Name", name), ("Amount", amount), ("Kind", new StackPanel { Children = { kept, usedUp } }), ("", part), ("", nice));
        var window = Build("Edit need", "Keeping it or using it up is the same for every goal that needs it, unless it's only for this one.", new StackPanel { Spacing = 10, Children = { form, problem } }, [("OK", true), ("Cancel", false)],
            ok => { if (ok) result = new RequirementChange(name.Text!.Trim(), typed, usedUp.IsChecked == true, part.IsChecked == true, nice.IsChecked == true); }, IsFilledIn);
        window.Opened += (_, _) => { name.Focus(); name.SelectAll(); };
        await window.ShowDialog(owner);
        return result;
    }

    public async Task<GoalAnswer?> EditGoal(GoalAnswer goal)
    {
        var title = new TextBox { Text = goal.Title };
        var lookup = new TextBox { Text = goal.Lookup, PlaceholderText = "Optional, the title when empty" };
        GoalAnswer? result = null;
        var window = Build("Edit goal", "Its title, and the name to look it up by when the sites call it something else.", Form(("Title", title), ("Look up as", lookup)), [("OK", true), ("Cancel", false)],
            ok => { if (ok) result = new GoalAnswer(title.Text!.Trim(), lookup.Text?.Trim() ?? ""); }, () => !string.IsNullOrWhiteSpace(title.Text));
        window.Opened += (_, _) => { title.Focus(); title.SelectAll(); };
        await window.ShowDialog(owner);
        return result;
    }

    /// <summary>Says what's wrong with a form.</summary>
    private static TextBlock Problem()
    {
        var problem = new TextBlock { TextWrapping = Avalonia.Media.TextWrapping.Wrap, IsVisible = false };
        problem[!TextBlock.ForegroundProperty] = problem.GetResourceObservable("DangerTextBrush").ToBinding();
        return problem;
    }

    private static string Describe(PasteChoice choice) => choice.Kind switch
    {
        ReferenceKind.Page => $"A web page: {choice.Url}",
        ReferenceKind.Table when CsvTable.Parse(choice.Data) is var table => $"A table with {table.Rows.Count} {(table.Rows.Count == 1 ? "row" : "rows")}, headed {string.Join(", ", table.Headings.Take(4))}",
        ReferenceKind.Picture => ImageSize.ReadSize(choice.Data) is { } size ? $"A picture, {size.Width} by {size.Height}" : "A picture",
        _ => "Text",
    };

    public async Task<IReadOnlyList<string>> PickReferenceFiles(string title, bool several)
    {
        var kind = new FilePickerFileType("Pictures, tables and text") { Patterns = [.. FilePickerFileTypes.ImageAll.Patterns ?? [], "*.csv", "*.md", "*.txt"] };
        var files = await owner.StorageProvider.OpenFilePickerAsync(new FilePickerOpenOptions { Title = title, AllowMultiple = several, FileTypeFilter = [kind] });
        return files.Select(f => f.TryGetLocalPath()).OfType<string>().ToList();
    }

    public async Task<LookupConfig?> EditSite(SiteFormViewModel form)
    {
        LookupConfig? result = null;
        var body = new SiteForm { DataContext = form };
        await Build(form.IsNew ? "Add site" : "Edit site", "A site with a page for each thing, such as a wiki. Every goal and need gets a link to it, found by its name.", body, [(form.IsNew ? "Add" : "OK", true), ("Cancel", false)],
            ok => { if (ok) result = form.Site; }, body.IsFilledIn).ShowDialog(owner);
        return result;
    }

    public async Task ShowSites(SitesViewModel sites)
    {
        var window = NewWindow("Look-up sites");
        var close = new Button { Content = "Close", IsCancel = true, HorizontalAlignment = HorizontalAlignment.Right };
        close.Click += (_, _) => window.Close();
        window.Content = new StackPanel { Margin = new Avalonia.Thickness(20), Spacing = 16, Width = 540, Children = { new ScrollViewer { MaxHeight = 520, Content = new SitesView { DataContext = sites } }, close } };
        await window.ShowDialog(owner);
    }

    private static List<string> TagList(string? typed) => (typed ?? "").Split(',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries).ToList();

    /// <summary>A box to type tags in, with the ones there are below it to switch on and off.</summary>
    private static Control TagPicker(TextBox box, IReadOnlyList<string> all)
    {
        if (all.Count == 0) return box;
        var chips = new WrapPanel { MaxWidth = 400, HorizontalAlignment = HorizontalAlignment.Left };
        foreach (var tag in all)
        {
            var chip = new Button { Content = new TextBlock { Text = tag }, Margin = new Avalonia.Thickness(0, 0, 6, 6) };
            chip.Classes.Add("chip");
            void Mark() => chip.Classes.Set("on", TagList(box.Text).Any(t => Names.Same(t, tag)));
            chip.Click += (_, _) =>
            {
                var now = TagList(box.Text);
                if (now.RemoveAll(t => Names.Same(t, tag)) == 0) now.Add(tag);
                box.Text = string.Join(", ", now);
            };
            box.TextChanged += (_, _) => Mark();
            Mark();
            chips.Children.Add(chip);
        }
        return new StackPanel { Spacing = 6, Children = { box, new ScrollViewer { MaxHeight = 110, Content = chips } } };
    }

    private static Control Form(params (string Label, Control Field)[] rows)
    {
        var grid = new Grid { ColumnDefinitions = new ColumnDefinitions("Auto,*"), MinWidth = 460, RowSpacing = 8, ColumnSpacing = 8 };
        for (var i = 0; i < rows.Length; i++)
        {
            grid.RowDefinitions.Add(new RowDefinition(GridLength.Auto));
            var label = new TextBlock { Text = rows[i].Label, VerticalAlignment = VerticalAlignment.Center };
            Grid.SetRow(label, i);
            Grid.SetRow(rows[i].Field, i);
            Grid.SetColumn(rows[i].Field, 1);
            grid.Children.Add(label);
            grid.Children.Add(rows[i].Field);
        }
        return grid;
    }

    public Task Inform(string title, string message) =>
        Build(title, message, null, [("OK", true)], _ => { }).ShowDialog(owner);

    private static Window Build(string title, string message, Control? body, (string Text, bool Value)[] buttons, Action<bool> done, Func<bool>? isFilledIn = null)
    {
        var window = NewWindow(title);
        var row = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 8, HorizontalAlignment = HorizontalAlignment.Right };
        foreach (var (text, value) in buttons)
        {
            var b = new Button { Content = text, IsDefault = value, IsCancel = !value };
            if (value) b.Classes.Add("accent");
            b.Click += (_, _) =>
            {
                if (value && isFilledIn?.Invoke() == false) return;   // the form says what's missing
                done(value);
                window.Close();
            };
            row.Children.Add(b);
        }
        window.Content = Layout(message, body, row);
        return window;
    }

    private static Window NewWindow(string title)
    {
        var window = new Window { Title = title, SizeToContent = SizeToContent.WidthAndHeight, CanResize = false, ShowInTaskbar = false, WindowStartupLocation = WindowStartupLocation.CenterOwner };
        WindowFrame.MatchTitleBar(window);
        return window;
    }

    private static Control Layout(string message, Control? body, Control buttons)
    {
        var panel = new StackPanel { Margin = new Avalonia.Thickness(20), Spacing = 16, MaxWidth = 540 };
        panel.Children.Add(new TextBlock { Text = message, TextWrapping = Avalonia.Media.TextWrapping.Wrap });
        if (body is not null) panel.Children.Add(body);
        panel.Children.Add(buttons);
        return panel;
    }
}
