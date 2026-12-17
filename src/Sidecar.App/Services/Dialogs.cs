using Avalonia.Controls;
using Avalonia.Layout;

namespace Sidecar.App.Services;

/// <summary>The questions view models ask the user. An interface so view models don't touch windows.</summary>
public interface IDialogs
{
    Task<string?> AskText(string title, string prompt, string initial = "");
    Task<bool> Confirm(string title, string message, string confirmText);
    /// <summary>Returns the index of the chosen option, or -1 when the dialog is closed.</summary>
    Task<int> Choose(string title, string message, params string[] options);
    Task Inform(string title, string message);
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
        var window = new Window { Title = title, SizeToContent = SizeToContent.WidthAndHeight, CanResize = false, WindowStartupLocation = WindowStartupLocation.CenterOwner };
        var row = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 8, HorizontalAlignment = HorizontalAlignment.Right };
        foreach (var (text, i) in buttons)
        {
            var b = new Button { Content = text };
            b.Click += (_, _) => { chosen = i; window.Close(); };
            row.Children.Add(b);
        }
        window.Content = Layout(message, null, row);
        await window.ShowDialog(owner);
        return chosen;
    }

    public Task Inform(string title, string message) =>
        Build(title, message, null, [("OK", true)], _ => { }).ShowDialog(owner);

    private static Window Build(string title, string message, Control? body, (string Text, bool Value)[] buttons, Action<bool> done)
    {
        var window = new Window { Title = title, SizeToContent = SizeToContent.WidthAndHeight, CanResize = false, WindowStartupLocation = WindowStartupLocation.CenterOwner };
        var row = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 8, HorizontalAlignment = HorizontalAlignment.Right };
        foreach (var (text, value) in buttons)
        {
            var b = new Button { Content = text, IsDefault = value, IsCancel = !value };
            b.Click += (_, _) => { done(value); window.Close(); };
            row.Children.Add(b);
        }
        window.Content = Layout(message, body, row);
        return window;
    }

    private static Control Layout(string message, Control? body, Control buttons)
    {
        var panel = new StackPanel { Margin = new Avalonia.Thickness(16), Spacing = 12, MaxWidth = 520 };
        panel.Children.Add(new TextBlock { Text = message, TextWrapping = Avalonia.Media.TextWrapping.Wrap });
        if (body is not null) panel.Children.Add(body);
        panel.Children.Add(buttons);
        return panel;
    }
}
