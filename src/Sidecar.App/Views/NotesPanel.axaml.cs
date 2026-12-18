using System.Text.Json;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.VisualTree;
using Sidecar.App.Controls;
using Sidecar.App.ViewModels;

namespace Sidecar.App.Views;

/// <summary>
/// Hosts the CodeMirror editor page (Editor/index.html) in a web view. Text goes in through
/// window.sidecar.load(); edits come back as {type:"changed", text}
/// messages, and Ctrl+clicked links as {type:"open", url}, which open in the default browser.
/// </summary>
public partial class NotesPanel : UserControl
{
    private readonly NativeWebView editor;
    private NotesViewModel? viewModel;
    private bool editorReady;
    private (string Text, EditorLoad How)? pending;

    public NotesPanel()
    {
        InitializeComponent();
        var page = new Uri(Path.Combine(AppContext.BaseDirectory, "Editor", "index.html"));
        editor = PageHost.CreateView(page);
        editor.WebMessageReceived += OnMessage;
        // The editor page never navigates; a click on a link inside a note shouldn't replace it.
        editor.NavigationStarted += (_, e) => { if (e.Request is { } uri && uri != page && !uri.IsFile) e.Cancel = true; };
        this.FindControl<Panel>("EditorHost")!.Children.Add(editor);
    }

    private void OnPickerOpened(object? sender, EventArgs e)
    {
        viewModel?.Picker.Reset();
        NoteFilter.Focus();
        if (viewModel?.Picker.Highlighted is { } open) NoteMatches.ScrollIntoView(open);
    }

    private void OnPickerKeyDown(object? sender, KeyEventArgs e)
    {
        if (viewModel?.Picker is not { } picker) return;
        switch (e.Key)
        {
            case Key.Down: picker.MoveHighlight(1); break;
            case Key.Up: picker.MoveHighlight(-1); break;
            case Key.PageDown: picker.MoveHighlight(8); break;
            case Key.PageUp: picker.MoveHighlight(-8); break;
            case Key.Enter: OpenHighlighted(); break;
            default: return;
        }
        e.Handled = true;
        if (picker.Highlighted is { } note) NoteMatches.ScrollIntoView(note);
    }

    // A tap on the list's empty space or scroll bar isn't a pick.
    private void OnMatchTapped(object? sender, TappedEventArgs e)
    {
        if ((e.Source as Visual)?.FindAncestorOfType<ListBoxItem>(includeSelf: true) is not null) OpenHighlighted();
    }

    private void OpenHighlighted()
    {
        if (viewModel?.Picker.OpenHighlighted() == true) NoteTitle.Flyout?.Hide();
    }

    protected override void OnDataContextChanged(EventArgs e)
    {
        base.OnDataContextChanged(e);
        if (viewModel is not null) viewModel.EditorLoadRequested -= Load;
        viewModel = DataContext as NotesViewModel;
        if (viewModel is not null)
        {
            viewModel.EditorLoadRequested += Load;
            if (viewModel.CurrentText is { } text) Load(text, EditorLoad.Open);
        }
    }

    private void Load(string text, EditorLoad how)
    {
        if (!editorReady) { pending = (text, how); return; }
        if (how == EditorLoad.Focus) editor.Focus();
        var options = JsonSerializer.Serialize(new { readOnly = how == EditorLoad.ReadOnly, focus = how == EditorLoad.Focus, keepPlace = how == EditorLoad.KeepPlace });
        _ = editor.InvokeScript($"window.sidecar.load({JsonSerializer.Serialize(text)}, {options})");
    }

    private void OnMessage(object? sender, WebMessageReceivedEventArgs e)
    {
        EditorMessage? message;
        try { message = JsonSerializer.Deserialize<EditorMessage>(e.Body ?? "", JsonOptions); }
        catch (JsonException) { return; }
        switch (message?.Type)
        {
            case "ready":
                editorReady = true;
                if (pending is { } p) { pending = null; Load(p.Text, p.How); }
                // The page reloaded under an open note. Put the text back, or the next
                // keystroke would save over the note with an empty page.
                else if (viewModel?.CurrentText is { } text) Load(text, EditorLoad.Open);
                break;
            case "changed" when message.Text is not null:
                viewModel?.OnEditorChanged(message.Text);
                break;
            case "open" when Uri.TryCreate(message.Url, UriKind.Absolute, out var url) && url.Scheme is "http" or "https":
                _ = TopLevel.GetTopLevel(this)?.Launcher.LaunchUriAsync(url);
                break;
        }
    }

    private static readonly JsonSerializerOptions JsonOptions = new() { PropertyNameCaseInsensitive = true };

    private sealed record EditorMessage(string Type, string? Text, string? Url);
}
