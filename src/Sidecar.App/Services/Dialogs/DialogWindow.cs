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

/// <summary>Small modal windows built in code; Avalonia has no built-in message box. Shared by the dialog classes.</summary>
internal static class DialogWindow
{
    internal static readonly (string Text, bool Accepts)[] OkOrCancel = [("OK", true), ("Cancel", false)];

    /// <summary>
    /// A dialog with a message, an optional body and a row of buttons. Each button closes it and gives
    /// <paramref name="done"/> whether it accepts; an accepting button waits until <paramref name="isFilledIn"/> agrees.
    /// </summary>
    internal static Window Build(string title, string message, Control? body, (string Text, bool Accepts)[] buttons, Action<bool> done, Func<bool>? isFilledIn = null)
    {
        var window = Create(title);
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
        window.Content = StackContent(message, body, row);
        return window;
    }

    internal static Window Create(string title)
    {
        var window = new Window { Title = title, SizeToContent = SizeToContent.WidthAndHeight, CanResize = false, ShowInTaskbar = false, WindowStartupLocation = WindowStartupLocation.CenterOwner };
        WindowFrame.MatchTitleBar(window);
        return window;
    }

    /// <summary>The message, then the body, then the buttons, top to bottom.</summary>
    internal static Control StackContent(string message, Control? body, Control buttons)
    {
        var panel = new StackPanel { Margin = new Thickness(20), Spacing = 16, MaxWidth = 540 };
        panel.Children.Add(new TextBlock { Text = message, TextWrapping = TextWrapping.Wrap });
        if (body is not null) panel.Children.Add(body);
        panel.Children.Add(buttons);
        return panel;
    }

    /// <summary>Labels on the left, fields on the right, one row each.</summary>
    internal static Control BuildForm(params (string Label, Control Field)[] rows)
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

    /// <summary>The red line that says what's wrong with a form, hidden until there is something.</summary>
    internal static TextBlock CreateProblemText()
    {
        var problem = new TextBlock { TextWrapping = TextWrapping.Wrap, IsVisible = false };
        problem[!TextBlock.ForegroundProperty] = problem.GetResourceObservable("DangerTextBrush").ToBinding();
        return problem;
    }

    /// <summary>Shows what's wrong, or hides the line when nothing is. True when nothing is.</summary>
    internal static bool ShowProblem(TextBlock problemText, string? problem)
    {
        problemText.Text = problem;
        problemText.IsVisible = problem is not null;
        return problem is null;
    }
}
