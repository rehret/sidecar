using System.Text.Json;
using Avalonia.Controls;
using Sidecar.App.Services;
using Sidecar.App.ViewModels.Notes;
using Sidecar.Core.Reference;

namespace Sidecar.App.Controls;

/// <summary>
/// The CodeMirror editor page (Editor/index.html) in a web view, for notes and reference texts.
/// Text goes in through window.sidecar.load(); edits come back as {type:"changed", id, text}
/// messages, and Ctrl+clicked links as {type:"open", url} or, for what's in Sidecar, {type:"link", text, line}.
/// A picture pasted while typing comes as {type:"pastePicture", id}; the picture itself is read from the clipboard here.
/// </summary>
public sealed class MarkdownEditor : Panel
{
    private static readonly JsonSerializerOptions JsonOptions = new() { PropertyNameCaseInsensitive = true };

    private readonly NativeWebView view;
    private bool ready;
    private (string Text, EditorLoad How, int Id, string? Folder)? pending;
    private string? targets;
    private int? pendingLine;

    public MarkdownEditor()
    {
        var page = new Uri(Path.Combine(AppContext.BaseDirectory, "Editor", "index.html"));
        view = PageHost.CreateView(page);
        view.WebMessageReceived += OnMessage;
        // The editor page never navigates; a click on a link inside the text shouldn't replace it.
        view.NavigationStarted += (_, e) => { if (e.Request is { } uri && uri != page && !uri.IsFile) e.Cancel = true; };
        Children.Add(view);
    }

    /// <summary>False where [[...]] is only text, as in a reference card's text.</summary>
    public bool NoteLinks { get; set; } = true;

    /// <summary>Typing changed the text: the text, and the load it was typed into.</summary>
    public event Action<string, int>? Changed;

    /// <summary>A [[link]] was Ctrl+clicked: what's in the brackets, and the line it's on.</summary>
    public event Action<string, int>? LinkFollowed;

    /// <summary>A link to a web page was opened.</summary>
    public event Action<Uri>? AddressOpened;

    /// <summary>The page started again with nothing in it, and wants the text back.</summary>
    public event Action? Emptied;

    /// <summary>A picture was pasted while typing: its bytes, and the load it was pasted into.</summary>
    public event Action<byte[], int>? PicturePasted;

    /// <param name="folder">The folder the text is in, which its pictures' links start from; null where nothing can be pasted.</param>
    public async void Load(string text, EditorLoad how, int id, string? folder)
    {
        if (!ready) { pending = (text, how, id, folder); return; }
        var pictures = folder is null ? null : new Uri(Path.TrimEndingDirectorySeparator(folder) + Path.DirectorySeparatorChar).AbsoluteUri;
        var options = JsonSerializer.Serialize(new { id, readOnly = how == EditorLoad.ReadOnly, focus = how == EditorLoad.Focus, keepPlace = how == EditorLoad.KeepPlace, noteLinks = NoteLinks, folder = pictures });
        try
        {
            await view.InvokeScript($"window.sidecar.load({JsonSerializer.Serialize(text)}, {options})");
            // Only now, or a key pressed in between would go to the previous text.
            if (how == EditorLoad.Focus) view.Focus();
        }
        catch (Exception) { }   // the web view is closing or restarting; "ready" asks for the text again if it comes back
    }

    /// <summary>What [[ can link to, as JSON.</summary>
    public async void ShowTargets(string json)
    {
        targets = json;
        if (!ready) return;   // "ready" sends them
        try { await view.InvokeScript($"window.sidecar.targets({json})"); }
        catch (Exception) { }   // closing
    }

    /// <summary>Types the text where the cursor is, unless another load came since.</summary>
    public async void Insert(string text, int id)
    {
        if (!ready) return;
        try { await view.InvokeScript($"window.sidecar.insert({JsonSerializer.Serialize(text)}, {id})"); }
        catch (Exception) { }   // closing
    }

    public async void GoToLine(int line)
    {
        if (!ready) { pendingLine = line; return; }
        try { await view.InvokeScript($"window.sidecar.goToLine({line})"); }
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
                ready = true;
                if (targets is { } json) ShowTargets(json);
                if (pending is { } p) { pending = null; Load(p.Text, p.How, p.Id, p.Folder); }
                // The page reloaded under an open text. Put it back, or the next
                // keystroke would save over the file with an empty page.
                else Emptied?.Invoke();
                if (pendingLine is { } line) { pendingLine = null; GoToLine(line); }
                break;
            case "changed" when message.Text is not null:
                Changed?.Invoke(message.Text, message.Id);
                break;
            case "link" when message.Text is not null:
                LinkFollowed?.Invoke(message.Text, message.Line);
                break;
            case "open" when Uri.TryCreate(message.Url, UriKind.Absolute, out var url) && url.Scheme is "http" or "https":
                AddressOpened?.Invoke(url);
                break;
            case "pastePicture":
                _ = PastePicture(message.Id);
                break;
        }
    }

    private async Task PastePicture(int id)
    {
        if (TopLevel.GetTopLevel(this)?.Clipboard is not { } clipboard) return;
        var copied = await Copied.ReadClipboard(clipboard);
        if (PictureIn(copied) is { } data) PicturePasted?.Invoke(data, id);
    }

    /// <summary>A copied picture, or a picture file copied in the file manager.</summary>
    private static byte[]? PictureIn(Copied copied)
    {
        if (copied.Choices.FirstOrDefault(c => c.Kind == ReferenceKind.Picture) is { } picture) return picture.Data;
        if (copied.Files.FirstOrDefault(f => ReferenceItem.KindOf(f) == ReferenceKind.Picture) is not { } file) return null;
        try { return ReferenceFiles.Read(file); }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException) { return null; }
    }

    private sealed record EditorMessage(string Type, string? Text, string? Url, int Id, int Line);
}
