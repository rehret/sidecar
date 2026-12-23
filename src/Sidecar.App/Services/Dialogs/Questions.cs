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

namespace Sidecar.App.Services.Dialogs;

/// <summary>Plain questions: a line of text, a yes or no, one of a few choices, one of a long list.</summary>
public sealed class Questions(Window owner) : IQuestions
{
    public async Task<string?> AskText(string title, string prompt, string initial = "")
    {
        var box = new TextBox { Text = initial, MinWidth = 320 };
        string? result = null;
        var window = DialogWindow.Build(title, prompt, box, DialogWindow.OkOrCancel, ok => { if (ok) result = box.Text; });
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
        var window = DialogWindow.Build(title, prompt, box, DialogWindow.OkOrCancel, ok => { if (ok) result = box.Text ?? ""; });
        window.Opened += (_, _) =>
        {
            box.Focus();
            box.CaretIndex = initial.Length;
        };
        await window.ShowDialog(owner);
        return result;
    }

    public async Task<bool> Confirm(string title, string message, string confirmText)
    {
        var confirmed = false;
        await DialogWindow.Build(title, message, null, [(confirmText, true), ("Cancel", false)], accepted => confirmed = accepted).ShowDialog(owner);
        return confirmed;
    }

    public async Task<int> Choose(string title, string message, params string[] options)
    {
        var chosen = -1;
        var window = DialogWindow.Create(title);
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
        window.Content = DialogWindow.StackContent(message, null, row);
        await window.ShowDialog(owner);
        return chosen;
    }

    public Task Inform(string title, string message) =>
        DialogWindow.Build(title, message, null, [("OK", true)], _ => { }).ShowDialog(owner);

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
        var window = DialogWindow.Build(title, message, body, DialogWindow.OkOrCancel, ok =>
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
}
