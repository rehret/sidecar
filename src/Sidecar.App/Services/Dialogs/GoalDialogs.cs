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
using Sidecar.Core.Lists.Goals;
using Sidecar.Core.Lists.Needs;
using Sidecar.Core.Reference;
using Sidecar.Core.Search;

namespace Sidecar.App.Services.Dialogs;

/// <summary>The forms for goals in lists: a goal, its needs, its links, grouping and starting one from a card.</summary>
public sealed class GoalDialogs(Window owner) : IGoalDialogs
{
    public async Task<GoalAnswer?> EditGoal(GoalAnswer goal)
    {
        var title = new TextBox { Text = goal.Title };
        var lookup = new TextBox { Text = goal.Lookup, PlaceholderText = "Optional, the title when empty" };
        const string message = "Its title, and the name to look it up by when the sites call it something else.";
        GoalAnswer? result = null;
        var window = DialogWindow.Build("Edit goal", message, DialogWindow.BuildForm(("Title", title), ("Look up as", lookup)), DialogWindow.OkOrCancel, ok =>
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

    public async Task<RequirementChange?> EditNeed(RequirementChange need)
    {
        var name = new TextBox { Text = need.Name };
        var amount = new TextBox { Text = need.Amount?.ToString() ?? "", PlaceholderText = "Optional" };
        var kept = new RadioButton { Content = "I keep it, one covers every goal", IsChecked = !need.Consumed };
        var usedUp = new RadioButton { Content = "It gets used up, each goal needs its own", IsChecked = need.Consumed };
        var part = new CheckBox { Content = "Only for this goal", IsChecked = need.GoalSpecific };
        var nice = new CheckBox { Content = "Nice to have, the goal can be finished without it", IsChecked = need.Optional };
        var problem = DialogWindow.CreateProblemText();
        int? typedAmount = null;

        string? FindProblem()
        {
            typedAmount = ParseAmount(amount.Text);
            if (string.IsNullOrWhiteSpace(name.Text)) return "Give it a name first.";
            if (!string.IsNullOrWhiteSpace(amount.Text) && typedAmount is null) return "The amount has to be a whole number, 1 or more.";
            return null;
        }

        var form = DialogWindow.BuildForm(("Name", name), ("Amount", amount), ("Kind", new StackPanel { Children = { kept, usedUp } }), ("", part), ("", nice));
        var body = new StackPanel { Spacing = 10, Children = { form, problem } };
        const string message = "Keeping it or using it up is the same for every goal that needs it, unless it's only for this one.";
        RequirementChange? result = null;
        var window = DialogWindow.Build("Edit need", message, body, DialogWindow.OkOrCancel, ok =>
        {
            if (ok) result = new RequirementChange(name.Text!.Trim(), typedAmount, usedUp.IsChecked == true, part.IsChecked == true, nice.IsChecked == true);
        }, () => DialogWindow.ShowProblem(problem, FindProblem()));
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

    public async Task<ListLink?> EditLink(string to, ListLink? link = null)
    {
        var title = new TextBox { Text = link?.Title ?? "", PlaceholderText = "Optional" };
        var url = new TextBox { Text = link?.Url ?? "", PlaceholderText = "https://" };
        ListLink? result = null;
        var heading = link is null ? "Add link" : "Edit link";
        var form = DialogWindow.BuildForm(("Address", url), ("Title", title));
        var window = DialogWindow.Build(heading, $"A web page for \"{to}\".", form, DialogWindow.OkOrCancel, ok =>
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
        body.Children.Add(DialogWindow.BuildForm(("Goal", name)));
        body.Children.Add(new ScrollViewer { Content = rows, MaxHeight = 320 });
        GroupChoice? result = null;
        const string message = "The entries you tick become what the goal needs, with their links. Name a new goal, or one that's already in this list.";
        var window = DialogWindow.Build("Group entries under a goal", message, body, [("Group", true), ("Cancel", false)], ok =>
        {
            if (!ok) return;
            var ticked = groupable.Where((_, index) => ticks[index].IsChecked == true).ToList();
            result = new GroupChoice(ticked, name.Text ?? "");
        });
        window.Opened += (_, _) => name.Focus();
        await window.ShowDialog(owner);
        return result;
    }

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
        var window = DialogWindow.Build("Start working on this", message, DialogWindow.BuildForm([.. rows]), [("Start", true), ("Cancel", false)], ok =>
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
}
