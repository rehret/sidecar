using System.Collections.ObjectModel;
using System.Text.Json;
using Avalonia.Threading;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using CommunityToolkit.Mvvm.Messaging;
using Sidecar.App.ViewModels.Messages;
using Sidecar.App.Services;
using Sidecar.App.Services.Dialogs;
using Sidecar.Core.Config;
using Sidecar.Core.IO;
using Sidecar.Core.Notes;

namespace Sidecar.App.ViewModels.Notes;

/// <summary>
/// The notes panel: the game's notes, the open note, autosave, and changes other programs make.
/// Edits save one second after typing stops, and whenever the note, the game or the window changes.
/// </summary>
public sealed partial class NotesViewModel : ObservableObject, ITellsWhatHappened, IDisposable, IRecipient<GameFilesChanging>, IRecipient<GameFilesChanged>
{
    private readonly NowPlaying nowPlaying;
    private readonly StatusLine status;
    private readonly IMessenger messenger;
    private readonly IRecycleBin recycleBin;
    private readonly string rescueFolder;
    private readonly DispatcherTimer saveTimer;
    private FolderWatcher? watcher;
    private NoteSession? session;
    private bool resolvingConflict;
    private bool openingNewNote;   // a note just created is ready to type in
    private bool keepSession;   // set while re-selecting the note that's already open

    /// <param name="nowPlaying">The open game and playthrough, which say what notes can link to.</param>
    /// <param name="status">The line at the bottom of the window, for what went wrong.</param>
    /// <param name="messenger">The window's messages: what this asks of the others, and what they ask of it.</param>
    public NotesViewModel(NowPlaying nowPlaying, StatusLine status, IMessenger messenger, IQuestions questions, IRecycleBin recycleBin, string? rescueFolder = null)
    {
        this.rescueFolder = rescueFolder ?? AppSettings.RescuedNotesFolder;
        (this.nowPlaying, this.status, this.messenger, this.questions, this.recycleBin) = (nowPlaying, status, messenger, questions, recycleBin);
        messenger.RegisterAll(this);
        nowPlaying.Reloaded += () => ShowLinks(nowPlaying.Map, nowPlaying.FindLinkChoices());
        Picker = new NotePickerViewModel(() => Notes, () => SelectedNote, note => { back.Clear(); SelectedNote = note; OnPropertyChanged(nameof(CanGoBack)); messenger.Send(new ScreenUsed()); });
        saveTimer = new DispatcherTimer { Interval = TimeSpan.FromSeconds(1) };
        saveTimer.Tick += (_, _) => { saveTimer.Stop(); Flush(); };
    }

    private readonly IQuestions questions;

    /// <summary>Raised to put text in the editor, with a number the editor sends back with each change.</summary>
    public event Action<string, EditorLoad, int>? EditorLoadRequested;

    /// <summary>Raised when a line of the open note should come into view, counted from 0.</summary>
    public event Action<int>? LineWanted;

    public void GoToLine(int line) => LineWanted?.Invoke(line);

    // ---- links between notes ----

    private readonly Stack<(string Path, int Line)> back = new();
    private NoteMap map = NoteMap.Empty;

    /// <summary>A link in the note was followed: its text, and the line it's on.</summary>
    public void OnLink(string text, int line) => messenger.Send(new NoteLinkFollowed(text, line));

    /// <summary>What "[[" can link to, the way the editor takes it.</summary>
    [ObservableProperty] private string linkChoices = "[]";

    /// <summary>The notes that link to the open one.</summary>
    public ObservableCollection<MentionViewModel> Mentions { get; } = [];
    public bool HasMentions => Mentions.Count > 0;
    public string MentionsText => Mentions.Count == 1 ? "Mentioned in 1 note" : $"Mentioned in {Mentions.Count} notes";
    [ObservableProperty] private bool showsMentions = true;
    [RelayCommand] private void SwitchMentions() => ShowsMentions = !ShowsMentions;

    public bool CanGoBack => back.Count > 0;

    /// <summary>The notes, or what they can link to, were read again.</summary>
    private void ShowLinks(NoteMap now, IReadOnlyList<LinkChoice> choices)
    {
        map = now;
        LinkChoices = JsonSerializer.Serialize(choices, JsonSerializerOptions.Web);
        ShowMentions();
    }

    private void ShowMentions()
    {
        Rows.Keep(Mentions, MentionViewModel.For(SelectedNote is { } note ? map.Mentions(NoteTargets.Of(note.Path)) : [], m => Follow(m.Path, m.Line, 0)), m => m.Shows);
        OnPropertyChanged(nameof(HasMentions));
        OnPropertyChanged(nameof(MentionsText));
    }

    /// <summary>The open note as it's typed, which can be ahead of its file.</summary>
    public NoteContents? Typed => session is null ? null : NoteContents.Of(session.Path, session.EditorText);

    /// <summary>Opens a note from the one that's open, to come back to.</summary>
    public void Follow(string path, int? line, int from)
    {
        if (Notes.FirstOrDefault(n => string.Equals(n.Path, path, StringComparison.OrdinalIgnoreCase)) is not { } note) return;
        if (SelectedNote is { } open && open != note)
        {
            back.Push((open.Path, from));
            OnPropertyChanged(nameof(CanGoBack));
        }
        SelectedNote = note;
        if (line is { } at) GoToLine(at);
        messenger.Send(new ScreenUsed());
    }

    [RelayCommand]
    private void GoBack()
    {
        while (back.TryPop(out var place))
        {
            if (Notes.FirstOrDefault(n => string.Equals(n.Path, place.Path, StringComparison.OrdinalIgnoreCase)) is not { } note) continue;   // renamed or gone
            SelectedNote = note;
            if (place.Line > 0) GoToLine(place.Line);
            break;
        }
        OnPropertyChanged(nameof(CanGoBack));
    }

    /// <summary>Makes a note for a link that led nowhere, and opens it.</summary>
    public void CreateFrom(string title, int from)
    {
        if (Game is null) return;
        try
        {
            Flush();
            var path = NoteFiles.Create(Game.NotesPath, title);
            ReloadList(SelectedNote?.Path);
            openingNewNote = true;
            try { Follow(path, null, from); }
            finally { openingNewNote = false; }
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException) { status.Message = $"Couldn't create the note: {e.Message}"; }
    }

    /// <summary>Sidecar itself just changed notes: shows the open one as it is now, before more is typed in it.</summary>
    public void TakeChanges() => _ = RefreshFromDisk();

    public void Receive(GameFilesChanging message) => Flush();

    public void Receive(GameFilesChanged message) => TakeChanges();

    private int loadId;

    private void LoadEditor(string text, EditorLoad how) => EditorLoadRequested?.Invoke(text, how, ++loadId);

    /// <summary>The folder the open note is in, which its pictures' links start from.</summary>
    public string? TextFolder => session is null ? null : Path.GetDirectoryName(session.Path);

    /// <summary>Saves a picture pasted into the open note and returns the Markdown that shows it, or null when there's nothing to paste it into.</summary>
    public string? PastePicture(byte[] data, int fromLoad)
    {
        if (session is null || fromLoad != loadId) return null;
        try { return PastedPictures.SaveBeside(session.Path, data, DateOnly.FromDateTime(DateTime.Now)); }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException)
        {
            status.Message = $"Couldn't save the picture: {e.Message}";
            return null;
        }
    }

    /// <summary>Puts the open note, unsaved edits included, back in an editor page that started over.</summary>
    public void ResendToEditor() => LoadEditor(session?.EditorText ?? "", session is null ? EditorLoad.ReadOnly : EditorLoad.Open);

    public NotePickerViewModel Picker { get; }

    public ObservableCollection<NoteItem> Notes { get; } = [];

    [ObservableProperty] private ReadableGame? game;
    [ObservableProperty] private NoteItem? selectedNote;

    public bool HasGame => Game is not null;
    public bool HasNotes => Notes.Count > 0;
    public bool ShowEmptyHint => HasGame && !HasNotes;

    public void Show(GameEntry? entry)
    {
        // A game whose game.yaml can't be read shows as no game.
        var shown = entry as ReadableGame;
        var sameGame = shown is not null && string.Equals(shown.FolderPath, Game?.FolderPath, StringComparison.OrdinalIgnoreCase);
        if (sameGame && session is not null && watcher is not null)
        {
            // The game was only re-read: leave the open note, its cursor and any unsaved typing alone.
            Game = shown;
            ReloadList(selectPath: SelectedNote?.Path);
            return;
        }
        var reopen = sameGame ? SelectedNote?.Path : null;
        if (!sameGame)
        {
            back.Clear();
            OnPropertyChanged(nameof(CanGoBack));
            ClearNotice();
        }
        FlushOrCopy();
        watcher?.Dispose();
        watcher = null;
        session = null;
        Game = shown;
        Notes.Clear();
        if (shown is not null)
        {
            foreach (var path in NoteFiles.List(shown.NotesPath)) Notes.Add(new NoteItem(path));
            watcher = FolderWatcher.Start(shown.FolderPath, async () => await RefreshFromDisk(), e => status.Message = $"Won't notice notes changed outside Sidecar: {e}");
        }
        NotifyListChanged();
        // Clear first: the new item can equal the old one (same path), and an equal value
        // wouldn't reopen the note.
        SelectedNote = null;
        SelectedNote = Notes.FirstOrDefault(n => string.Equals(n.Path, reopen, StringComparison.OrdinalIgnoreCase)) ?? Notes.FirstOrDefault();
    }

    partial void OnSelectedNoteChanged(NoteItem? oldValue, NoteItem? newValue)
    {
        ShowMentions();
        if (keepSession) return;
        if (session is not null && oldValue is not null && session.Path == oldValue.Path) FlushOrCopy();
        session = null;
        if (newValue is null) { LoadEditor("", EditorLoad.ReadOnly); return; }
        try
        {
            session = NoteSession.Open(newValue.Path);
            LoadEditor(session.EditorText, openingNewNote ? EditorLoad.Focus : EditorLoad.Open);
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException)
        {
            status.Message = $"Couldn't open {newValue.Title}: {e.Message}";
            LoadEditor("", EditorLoad.ReadOnly);
        }
    }

    /// <summary>
    /// Saves, then lets go of the open note and the folder watcher without clearing the panel,
    /// so the settings screens can rename or delete the game's folder. Show() picks up again.
    /// </summary>
    public void Detach()
    {
        FlushOrCopy();
        watcher?.Dispose();
        watcher = null;
        session = null;
    }

    /// <summary>
    /// The editor's text changed by typing. Messages take a moment to arrive, so one can belong to
    /// the note or the version that was open before; saving that would overwrite the wrong text.
    /// </summary>
    public void OnEditorChanged(string text, int fromLoad)
    {
        if (session is null || fromLoad != loadId) return;
        session.Edit(text);
        saveTimer.Stop();
        saveTimer.Start();
        messenger.Send(new ScreenUsed());
    }

    /// <summary>Saves any pending edit now; asks the user when the file changed outside Sidecar meanwhile.</summary>
    public void Flush()
    {
        if (TrySave() == SaveResult.Conflict && session is { } note) _ = ResolveConflict(note);
    }

    /// <summary>
    /// Saves before letting go of the note. When that fails, or there's a conflict and no time to
    /// ask, the editor's text is kept as a copy: beside the note, else in the rescue folder.
    /// </summary>
    private void FlushOrCopy()
    {
        var result = TrySave();
        if (result is not (SaveResult.Conflict or SaveResult.Failed) || session is null) return;
        if (copied is { } last && ReferenceEquals(last.Note, session) && last.Text == session.EditorText) return;
        var why = result == SaveResult.Conflict ? "the note changed outside Sidecar" : "the note couldn't be saved";
        var beside = Path.GetDirectoryName(session.Path)!;
        // A missing folder means the game was renamed or deleted; don't bring it back.
        foreach (var folder in new[] { beside, rescueFolder }.Where(f => f == rescueFolder || Directory.Exists(f)))
        {
            try
            {
                var copy = session.SaveCopy(folder);
                copied = (session, session.EditorText);
                status.Message = $"Saved your version as {(folder == beside ? NoteFiles.Title(copy) : copy)}; {why}.";
                return;
            }
            catch (Exception e) when (e is IOException or UnauthorizedAccessException) { status.Message = $"Couldn't save a copy: {e.Message}"; }
        }
    }

    private (NoteSession Note, string Text)? copied;   // so one failure doesn't leave several copies

    private SaveResult TrySave()
    {
        saveTimer.Stop();
        if (session is null) return SaveResult.Unchanged;
        try { return session.Save(); }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException)
        {
            status.Message = $"Couldn't save {NoteFiles.Title(session.Path)}: {e.Message}";
            return SaveResult.Failed;
        }
    }

    [RelayCommand]
    private async Task NewNote()
    {
        if (Game is null) return;
        var title = await questions.AskText("New note", "Note title:");
        if (title is null) return;
        try
        {
            FlushOrCopy();
            var path = NoteFiles.Create(Game.NotesPath, title);
            openingNewNote = true;
            try { ReloadList(selectPath: path); }
            finally { openingNewNote = false; }
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException) { status.Message = $"Couldn't create the note: {e.Message}"; }
    }

    [RelayCommand]
    private async Task RenameNote()
    {
        if (SelectedNote is not { } note) return;
        var title = await questions.AskText("Rename note", "New title:", note.Title);
        if (title is null || title == note.Title || Rename(note.Path, title) is not { } path) return;
        renamed = (path, note.Title);
        (Notice, CanUndo) = ($"{note.Title} is called {NoteFiles.Title(path)} now", true);
        Said?.Invoke(Notice, true);
    }

    // ---- saying what just happened ----

    private (string Path, string Was)? renamed;
    [ObservableProperty] private string? notice;
    [ObservableProperty] private bool canUndo;
    public event Action<string, bool>? Said;

    /// <summary>Renames back, so links that were typed since follow too.</summary>
    [RelayCommand]
    private void Undo()
    {
        if (renamed is not var (path, was)) return;
        ClearNotice();
        Rename(path, was);
    }

    private void ClearNotice() => (renamed, CanUndo, Notice) = (null, false, null);

    /// <summary>Returns the new path, or null when it didn't work. The note that's open stays open.</summary>
    private string? Rename(string path, string title)
    {
        try
        {
            FlushOrCopy();
            // With a playthrough open, the links to the note follow it.
            var newPath = nowPlaying.Open?.CreateNoteLinkEditor(recycleBin) is { } links ? links.RenameNote(path, title) : NoteFiles.Rename(path, title);
            var isOpen = string.Equals(SelectedNote?.Path, path, StringComparison.OrdinalIgnoreCase);
            if (isOpen) session?.MovedTo(newPath);
            ReloadList(selectPath: isOpen ? newPath : SelectedNote?.Path);
            TakeChanges();   // it can link to itself
            return newPath;
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException)
        {
            status.Message = $"Couldn't rename the note: {e.Message}";
            return null;
        }
    }

    [RelayCommand]
    private async Task DeleteNote()
    {
        if (SelectedNote is not { } note) return;
        if (!await questions.Confirm("Delete note", $"Move \"{note.Title}\" to the Recycle Bin?", "Delete")) return;
        try
        {
            FlushOrCopy();
            recycleBin.Delete(note.Path);
            session = null;   // only once the file is gone; a failed delete leaves the note open and saving
            ReloadList(selectPath: null);
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException or OperationCanceledException) { status.Message = $"Couldn't delete the note: {e.Message}"; }
    }

    public async Task RefreshFromDisk()
    {
        if (Game is null || resolvingConflict) return;
        if (session is not null)
        {
            switch (session.CheckDisk())
            {
                case DiskChange.Reloaded:
                    LoadEditor(session.EditorText, EditorLoad.KeepPlace);
                    break;
                case DiskChange.Conflict:
                    await ResolveConflict(session);
                    break;
                case DiskChange.Deleted:
                    // Typing that was never saved puts the note back rather than vanishing with it.
                    if (session.HasUnsavedEdits) FlushOrCopy();
                    if (!File.Exists(session.Path)) session = null;
                    break;
            }
        }
        ReloadList(selectPath: SelectedNote?.Path);
    }

    private async Task ResolveConflict(NoteSession note)
    {
        if (resolvingConflict) return;
        resolvingConflict = true;
        try
        {
            saveTimer.Stop();
            var choice = await questions.Choose("Note changed",
                $"\"{NoteFiles.Title(note.Path)}\" changed outside Sidecar while you had unsaved edits here. " +
                "Keeping yours moves the other version to the Recycle Bin.",
                "Keep my version", "Load the version on disk");
            if (!ReferenceEquals(note, session)) return;   // the note was closed while the dialog was up
            if (choice == 0) note.KeepMine(recycleBin);
            else if (choice == 1)
            {
                note.LoadDisk();
                LoadEditor(note.EditorText, EditorLoad.KeepPlace);
            }
            // Closed without choosing: nothing is written; the next edit asks again.
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException) { status.Message = e.Message; }
        finally { resolvingConflict = false; }
    }

    /// <summary>Re-lists the notes, selecting the given path (or the first note) and keeping the open session when it's still selected.</summary>
    private void ReloadList(string? selectPath)
    {
        if (Game is null) return;
        var paths = NoteFiles.List(Game.NotesPath);
        var current = SelectedNote?.Path;
        if (paths.SequenceEqual(Notes.Select(n => n.Path)) && string.Equals(selectPath, current, StringComparison.OrdinalIgnoreCase) && (session is not null || current is null))
            return;

        Notes.Clear();
        foreach (var path in paths) Notes.Add(new NoteItem(path));
        NotifyListChanged();
        var target = Notes.FirstOrDefault(n => string.Equals(n.Path, selectPath, StringComparison.OrdinalIgnoreCase)) ?? Notes.FirstOrDefault();
        if (target is not null && session is not null && string.Equals(target.Path, session.Path, StringComparison.OrdinalIgnoreCase))
        {
            // Same note still open: swap the list item without reopening (and reloading) it.
            keepSession = true;
            try { SelectedNote = target; }
            finally { keepSession = false; }
        }
        else
        {
            SelectedNote = null;
            SelectedNote = target;
        }
    }

    private void NotifyListChanged()
    {
        Picker.ListChanged();
        OnPropertyChanged(nameof(HasNotes));
        OnPropertyChanged(nameof(HasGame));
        OnPropertyChanged(nameof(ShowEmptyHint));
    }

    public void Dispose()
    {
        FlushOrCopy();
        watcher?.Dispose();
    }
}


public sealed record NoteItem(string Path)
{
    public string Title => NoteFiles.Title(Path);
}
