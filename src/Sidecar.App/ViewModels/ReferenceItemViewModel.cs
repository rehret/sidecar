using System.ComponentModel;
using Avalonia.Media.Imaging;
using Avalonia.Threading;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using Sidecar.App.Services;
using Sidecar.Core.Config;
using Sidecar.Core.IO;
using Sidecar.Core.Lists;
using Sidecar.Core.Notes;
using Sidecar.Core.Reference;

namespace Sidecar.App.ViewModels;

/// <summary>An item that's open: a picture, a table or a text, or why it can't be shown.</summary>
public sealed partial class ReferenceItemViewModel : ObservableObject
{
    private const int WidestPicture = 8192;

    private readonly ReferenceViewModel owner;
    private readonly string path;
    private readonly DispatcherTimer saveTimer = new() { Interval = TimeSpan.FromSeconds(1) };
    private byte[]? pictureData;
    private NoteSession? session;

    public ReferenceItemViewModel(ReferenceViewModel owner, ReferenceItem item, string path)
    {
        this.owner = owner;
        this.path = path;
        Item = item;
        saveTimer.Tick += (_, _) => SaveText();
        if (item.Kind == ReferenceKind.Table) Table = new TableViewModel((before, after) => owner.Save(item.File!, before, after),
            typed => owner.Report($"{Name} changed outside Sidecar, so what you typed wasn't saved: {typed}"));
        Refresh(item);
    }

    public ReferenceItem Item { get; private set; }
    public string Name => Item.Name;
    public IReadOnlyList<string> Groups => Item.Groups;
    public string? SourceSite => GameLibrary.IsWebUrl(Item.Source) ? LinkLabel.Short(Item.Source!, "") : null;
    public TableViewModel? Table { get; }
    public bool IsMissing => Item.IsMissing;
    public bool IsMarkdown => Item.IsMarkdown;
    private bool IsText => Item.Kind == ReferenceKind.Text && Problem is null;
    public bool ShowsTable => Table is not null && Problem is null;
    public bool ShowsPicture => Picture is not null && Problem is null;
    public bool ShowsReading => IsText && !IsEditing;

    [ObservableProperty, NotifyPropertyChangedFor(nameof(ShowsPicture))] private Bitmap? picture;
    /// <summary>The text as it's read.</summary>
    [ObservableProperty] private string? text;
    /// <summary>The text as it's typed.</summary>
    [ObservableProperty] private string? typedText;
    [ObservableProperty, NotifyPropertyChangedFor(nameof(ShowsReading))] private bool isEditing;
    /// <summary>Why it can't be shown.</summary>
    [ObservableProperty, NotifyPropertyChangedFor(nameof(ShowsPicture)), NotifyPropertyChangedFor(nameof(ShowsTable)), NotifyPropertyChangedFor(nameof(ShowsReading))] private string? problem;
    /// <summary>The line that was searched for, to bring into view.</summary>
    [ObservableProperty] private int? line;

    public void Refresh(ReferenceItem item)
    {
        Item = item;
        foreach (var name in new[] { nameof(Name), nameof(Groups), nameof(SourceSite), nameof(IsMissing) }) OnPropertyChanged(name);
        if (item.IsMissing && session is null) { Problem = $"The file {item.File} is gone from this game's reference folder."; return; }
        try { Read(); }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException) { Problem = $"Couldn't read {item.File}: {e.Message}"; }
    }

    private void Read()
    {
        string? wrong = null;
        switch (Item.Kind)
        {
            case ReferenceKind.Picture:
                var data = ReferenceFiles.Read(path);
                if (data.SameAs(pictureData)) break;
                var old = Picture;
                try { Picture = FilePreview.Open(data, WidestPicture); }
                catch (Exception) { Picture = null; }   // half copied, or not a picture after all
                old?.Dispose();
                pictureData = Picture is null ? null : data;
                if (Picture is null) wrong = "This picture can't be shown: it's damaged, too large, or of a kind Sidecar doesn't know.";
                break;
            case ReferenceKind.Table:
                Table!.Load(ReferenceFiles.Read(path));
                break;
            case ReferenceKind.Text:
                if (session is not null) CheckText();
                else Text = TextFile.Decode(ReferenceFiles.Read(path)).Text;
                break;
            default:
                wrong = $"Sidecar can't show {Path.GetExtension(Item.File)} files. Pictures, .csv, .md and .txt work.";
                break;
        }
        Problem = wrong;
    }

    // ---- typing in a text ----

    [RelayCommand]
    private void EditText()
    {
        try { session = NoteSession.Open(path); }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException)
        {
            owner.Report($"Couldn't open {Item.File}: {e.Message}");
            return;
        }
        TypedText = session.EditorText;
        IsEditing = true;
    }

    partial void OnTypedTextChanged(string? value)
    {
        var typed = (value ?? "").Replace("\r\n", "\n");
        if (session is null || typed == session.EditorText) return;
        session.Edit(typed);
        saveTimer.Stop();
        saveTimer.Start();
    }

    /// <summary>Back to reading.</summary>
    [RelayCommand]
    private void FinishText()
    {
        if (session is null || !SaveText()) return;
        Text = session.EditorText;
        session = null;
        IsEditing = false;
    }

    /// <summary>The file changed: outside Sidecar, or because Sidecar saved it.</summary>
    private void CheckText()
    {
        switch (session!.CheckDisk())
        {
            case DiskChange.Reloaded: TypedText = session.EditorText; break;
            case DiskChange.Conflict: KeepAsCopy("it changed outside Sidecar"); break;
        }
    }

    /// <summary>False when the text couldn't go to its own file.</summary>
    private bool SaveText()
    {
        saveTimer.Stop();
        if (session is null) return true;
        try
        {
            if (session.Save() != SaveResult.Conflict) return true;
            KeepAsCopy("it changed outside Sidecar");
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException) { owner.Report($"Couldn't save {Name}: {e.Message}"); }
        return false;
    }

    /// <summary>Puts what was typed in a file of its own, and takes over the file as it is now. Neither version is lost.</summary>
    private void KeepAsCopy(string why)
    {
        // A missing folder means the game was renamed or deleted; don't bring it back.
        foreach (var folder in new[] { Path.GetDirectoryName(path)!, AppSettings.RescuedNotesFolder }.Where(f => f == AppSettings.RescuedNotesFolder || Directory.Exists(f)))
        {
            try
            {
                var copy = session!.SaveCopy(folder);
                owner.Report($"Saved your version of {Name} as {copy}; {why}.");
                if (File.Exists(path)) session.LoadDisk();
                TypedText = session.EditorText;
                return;
            }
            catch (Exception e) when (e is IOException or UnauthorizedAccessException) { owner.Report($"Couldn't save a copy: {e.Message}"); }
        }
    }

    /// <summary>Saves whatever is still being typed.</summary>
    public void Flush()
    {
        if (Table?.Flush() == false && Table.Unsaved is { } table) KeepTable(table);
        if (!SaveText() && session is { HasUnsavedEdits: true }) KeepAsCopy("it couldn't be saved");
    }

    /// <summary>Puts a table that can't be written, such as one that's open in Excel, beside it.</summary>
    private void KeepTable(byte[] data)
    {
        foreach (var folder in new[] { Path.GetDirectoryName(path)!, AppSettings.RescuedNotesFolder }.Where(f => f == AppSettings.RescuedNotesFolder || Directory.Exists(f)))
        {
            try
            {
                Directory.CreateDirectory(folder);
                var copy = FileNames.Unused($"{Path.GetFileNameWithoutExtension(path)} (Sidecar copy)", Path.GetExtension(path), f => File.Exists(Path.Combine(folder, f)));
                WholeFile.Write(Path.Combine(folder, copy), data);
                Table!.Pending?.Cancel();
                Table.Pending = null;
                owner.Report($"Saved your version of {Name} as {copy}; it couldn't be written to its own file.");
                return;
            }
            catch (Exception e) when (e is IOException or UnauthorizedAccessException) { owner.Report($"Couldn't save a copy: {e.Message}"); }
        }
    }

    public void Close()
    {
        Flush();
        session = null;
        var old = Picture;
        Picture = null;
        old?.Dispose();
    }

    // ---- what can be done with it ----

    [RelayCommand] private void Back() => owner.CloseItem();
    [RelayCommand] private void OpenSource() => owner.OpenSource(Item);
    [RelayCommand] private Task Edit() => owner.Edit(Item);
    [RelayCommand] private void Delete() => owner.Delete(Item);
    [RelayCommand] private Task ReplaceWithFile() => owner.ReplaceWithFile(Item);

    /// <summary>Files that could be this item's, renamed outside Sidecar.</summary>
    public IReadOnlyList<string> Candidates => owner.Unlisted;
    public void Reattach(string file) => owner.Reattach(Item, file);
    public void OpenLink(string url) => owner.OpenAddress(url);
    public void Report(string text) => owner.Report(text);

    /// <summary>Puts what was copied in this item's place: the same kind of thing when that's there, else the likeliest.</summary>
    public void ReplaceWith(Copied copied)
    {
        if (copied.Files.Count > 0) owner.ReplaceWithFile(Item, copied.Files[0]);
        else if (copied.Choices.Count > 0) owner.Replace(Item, copied.Choices.FirstOrDefault(c => c.Kind == Item.Kind) ?? copied.Choices[0]);
        else Report("There's nothing on the clipboard that can take its place.");
    }
}
