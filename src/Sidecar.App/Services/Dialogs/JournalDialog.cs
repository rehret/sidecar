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

/// <summary>The form for a journal entry.</summary>
public sealed class JournalDialog(Window owner) : IJournalDialogs
{
    public async Task<(string Happened, string Next)?> EditJournal(string happened, string next, string? problem = null)
    {
        TextBox CreateBox(string text, int lines) => new() { Text = text, AcceptsReturn = true, TextWrapping = TextWrapping.Wrap, Height = lines * 22, MaxWidth = 440 };
        var happenedBox = CreateBox(happened, 6);
        var nextBox = CreateBox(next, 3);
        (string, string)? result = null;
        var form = DialogWindow.BuildForm(("Happened", happenedBox), ("Next", nextBox));
        var window = DialogWindow.Build("Edit entry", problem ?? "What happened, and what was next.", form, DialogWindow.OkOrCancel, ok =>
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
}
