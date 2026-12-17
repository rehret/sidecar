using System.Text.Json;
using Avalonia.Controls;
using Sidecar.App.Controls;
using Sidecar.App.ViewModels;

namespace Sidecar.App.Views;

/// <summary>
/// Hosts the CodeMirror editor page (Editor/index.html) in a web view. Text goes in through
/// window.sidecar.load(); edits come back as {type:"changed", text} messages.
/// </summary>
public partial class NotesPanel : UserControl
{
    private readonly NativeWebView editor;
    private NotesViewModel? viewModel;
    private bool editorReady;
    private (string Text, bool ReadOnly)? pending;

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

    protected override void OnDataContextChanged(EventArgs e)
    {
        base.OnDataContextChanged(e);
        if (viewModel is not null) viewModel.EditorLoadRequested -= Load;
        viewModel = DataContext as NotesViewModel;
        if (viewModel is not null)
        {
            viewModel.EditorLoadRequested += Load;
            if (viewModel.CurrentText is { } text) Load(text, false);
        }
    }

    private void Load(string text, bool readOnly)
    {
        if (!editorReady) { pending = (text, readOnly); return; }
        _ = editor.InvokeScript($"window.sidecar.load({JsonSerializer.Serialize(text)}, {(readOnly ? "true" : "false")})");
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
                if (pending is { } p) { pending = null; Load(p.Text, p.ReadOnly); }
                break;
            case "changed" when message.Text is not null:
                viewModel?.OnEditorChanged(message.Text);
                break;
        }
    }

    private static readonly JsonSerializerOptions JsonOptions = new() { PropertyNameCaseInsensitive = true };

    private sealed record EditorMessage(string Type, string? Text);
}
