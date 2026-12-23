using System.Text.Json;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Interactivity;
using Avalonia.VisualTree;
using Sidecar.App.Controls;
using Sidecar.App.ViewModels.Notes;

namespace Sidecar.App.Views.Notes;

/// <summary>
/// Hosts the CodeMirror editor page (Editor/index.html) in a web view. Text goes in through
/// window.sidecar.load(); edits come back as {type:"changed", id, text}
/// messages, and Ctrl+clicked links as {type:"open", url}, which open in the default browser,
/// or {type:"link", text, line} for what's in Sidecar.
/// </summary>
public partial class NotesPanel : UserControl
{
    private readonly NativeWebView editor;
    private NotesViewModel? viewModel;
    private bool editorReady;
    private (string Text, EditorLoad How, int Id)? pending;
    private int? pendingLine;

    public NotesPanel()
    {
        InitializeComponent();
        var page = new Uri(Path.Combine(AppContext.BaseDirectory, "Editor", "index.html"));
        editor = PageHost.CreateView(page);
        editor.WebMessageReceived += OnMessage;
        // The editor page never navigates; a click on a link inside a note shouldn't replace it.
        editor.NavigationStarted += (_, e) => { if (e.Request is { } uri && uri != page && !uri.IsFile) e.Cancel = true; };
        // Before the text box and the list get the key: both swallow some of these.
        PickerContent.AddHandler(KeyDownEvent, OnPickerKeyDown, RoutingStrategies.Tunnel);
        this.FindControl<Panel>("EditorHost")!.Children.Add(editor);
    }

    /// <summary>Space to leave at the right end of the header, where the window's own buttons are.</summary>
    public double HeaderRoom { set => Header.Padding = new Thickness(6, 0, value, 0); }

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
        if (viewModel is not null)
        {
            viewModel.EditorLoadRequested -= Load;
            viewModel.LineWanted -= GoToLine;
            viewModel.PropertyChanged -= OnViewModelChanged;
        }
        viewModel = DataContext as NotesViewModel;
        if (viewModel is not null)
        {
            viewModel.EditorLoadRequested += Load;
            viewModel.LineWanted += GoToLine;
            viewModel.PropertyChanged += OnViewModelChanged;
            viewModel.ResendToEditor();
        }
    }

    private async void Load(string text, EditorLoad how, int id)
    {
        if (!editorReady) { pending = (text, how, id); return; }
        var options = JsonSerializer.Serialize(new { id, readOnly = how == EditorLoad.ReadOnly, focus = how == EditorLoad.Focus, keepPlace = how == EditorLoad.KeepPlace });
        try
        {
            await editor.InvokeScript($"window.sidecar.load({JsonSerializer.Serialize(text)}, {options})");
            // Only now, or a key pressed in between would go to the previous note.
            if (how == EditorLoad.Focus) editor.Focus();
        }
        catch (Exception) { }   // the web view is closing or restarting; "ready" resends the text if it comes back
    }

    private void OnViewModelChanged(object? sender, System.ComponentModel.PropertyChangedEventArgs e) { if (e.PropertyName == nameof(NotesViewModel.LinkChoices)) SendChoices(); }

    private async void SendChoices()
    {
        if (!editorReady || viewModel is null) return;   // "ready" sends them
        try { await editor.InvokeScript($"window.sidecar.targets({viewModel.LinkChoices})"); }
        catch (Exception) { }   // closing
    }

    private async void GoToLine(int line)
    {
        if (!editorReady) { pendingLine = line; return; }
        try { await editor.InvokeScript($"window.sidecar.goToLine({line})"); }
        catch (Exception) { }   // closing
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
                SendChoices();
                if (pending is { } p) { pending = null; Load(p.Text, p.How, p.Id); }
                // The page reloaded under an open note. Put the text back, or the next
                // keystroke would save over the note with an empty page.
                else viewModel?.ResendToEditor();
                if (pendingLine is { } line) { pendingLine = null; GoToLine(line); }
                break;
            case "changed" when message.Text is not null:
                viewModel?.OnEditorChanged(message.Text, message.Id);
                break;
            case "link" when message.Text is not null:
                viewModel?.OnLink(message.Text, message.Line);
                break;
            case "open" when Uri.TryCreate(message.Url, UriKind.Absolute, out var url) && url.Scheme is "http" or "https":
                _ = TopLevel.GetTopLevel(this)?.Launcher.LaunchUriAsync(url);
                break;
        }
    }

    private static readonly JsonSerializerOptions JsonOptions = new() { PropertyNameCaseInsensitive = true };

    private sealed record EditorMessage(string Type, string? Text, string? Url, int Id, int Line);
}
