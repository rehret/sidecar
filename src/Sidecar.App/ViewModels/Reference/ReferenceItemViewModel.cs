using System.Collections.ObjectModel;
using Avalonia.Media.Imaging;
using Avalonia.Threading;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using Sidecar.App.Services;
using Sidecar.App.Services.Pictures;
using Sidecar.App.ViewModels.Lists;
using Sidecar.App.ViewModels.Notes;
using Sidecar.Core.Config;
using Sidecar.Core.IO;
using Sidecar.Core.Lists;
using Sidecar.Core.Lists.Goals;
using Sidecar.Core.Lists.Lookups;
using Sidecar.Core.Notes;
using Sidecar.Core.Reference;

namespace Sidecar.App.ViewModels.Reference;

/// <summary>An item that's open: a picture, a table or a text, or why it can't be shown.</summary>
public sealed partial class ReferenceItemViewModel : ObservableObject
{
    private const int WidestPicture = 8192;

    private readonly ReferenceViewModel owner;
    private readonly string path;
    private readonly DispatcherTimer saveTimer = new() { Interval = TimeSpan.FromSeconds(1) };
    private byte[]? pictureData;
    private NoteSession? session;
    private int loadId;
    private bool typedInEditor;

    public ReferenceItemViewModel(ReferenceViewModel owner, ReferenceItem item, string path)
    {
        this.owner = owner;
        this.path = path;
        Item = item;
        saveTimer.Tick += (_, _) => SaveText();
        if (item is FileCard { Kind: ReferenceKind.Table } table) Table = new TableViewModel((before, after) => owner.Save(table.File, before, after),
            typed => owner.Report($"{Name} changed outside Sidecar, so what you typed wasn't saved: {typed}"));
        Refresh(item);
    }

    public ReferenceItem Item { get; private set; }

    /// <summary>A page from the sidebar, open here for a while: a website only, and none of Reference's own.</summary>
    public bool IsSidebarPage { get; init; }
    public bool IsReferenceItem => !IsSidebarPage;
    public string Name => Item.Name;
    public IReadOnlyList<string> Groups => Item.Groups;
    /// <summary>Its tags. Picking one takes it off.</summary>
    public IReadOnlyList<TagChoiceViewModel> Tags => TagChoices.Where(t => t.IsOn).ToList();
    public IReadOnlyList<TagChoiceViewModel> TagChoices => owner.TagChoicesFor(Item);
    public string? SourceSite => Item is FileCard { Source: { } source } && GameLibrary.IsWebUrl(source) ? LinkLabel.Short(source, "") : null;
    public TableViewModel? Table { get; }
    public bool IsMissing => Item is FileCard { IsMissing: true };
    public bool IsMarkdown => Item is FileCard { IsMarkdown: true };
    private bool IsText => Item.Kind == ReferenceKind.Text && Problem is null;
    public bool ShowsTable => Table is not null && Problem is null;
    public bool ShowsPicture => Picture is not null && Problem is null;
    public bool ShowsReading => IsText && !IsEditing;
    /// <summary>A Markdown text is read and typed in the notes editor; a plain one as it is, with a text box to type in.</summary>
    public bool ShowsEditor => IsText && IsMarkdown;
    public bool ShowsPlainReading => ShowsReading && !IsMarkdown;
    public bool ShowsPlainTyping => IsEditing && !IsMarkdown;

    [ObservableProperty, NotifyPropertyChangedFor(nameof(ShowsPicture))] private Bitmap? picture;
    /// <summary>The text as it's read.</summary>
    [ObservableProperty] private string? text;
    /// <summary>The text as it's typed.</summary>
    [ObservableProperty] private string? typedText;
    [ObservableProperty, NotifyPropertyChangedFor(nameof(ShowsReading)), NotifyPropertyChangedFor(nameof(ShowsPlainReading)), NotifyPropertyChangedFor(nameof(ShowsPlainTyping))] private bool isEditing;
    /// <summary>Why it can't be shown.</summary>
    [ObservableProperty, NotifyPropertyChangedFor(nameof(ShowsPicture)), NotifyPropertyChangedFor(nameof(ShowsTable)), NotifyPropertyChangedFor(nameof(ShowsReading)),
     NotifyPropertyChangedFor(nameof(ShowsEditor)), NotifyPropertyChangedFor(nameof(ShowsPlainReading))] private string? problem;
    /// <summary>The line that was searched for, to bring into view.</summary>
    [ObservableProperty] private int? line;

    public void Refresh(ReferenceItem item)
    {
        Item = item;
        ReadGoal();
        if (item is FileCard { IsMissing: true } missing && session is null) { Problem = $"The file {missing.File} is gone from this game's reference folder."; return; }
        try { Read(); }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException) { Problem = $"Couldn't read {item.Location}: {e.Message}"; }
    }

    // ---- its goal, notes and what it includes ----

    private ListScreenViewModel? goalScreen;

    /// <summary>The card's goal in this playthrough, as its list shows it.</summary>
    public GoalRowViewModel? Goal { get; private set; }
    public bool HasGoal => Goal is not null;
    public bool HasNoGoal => Goal is null;
    public bool CanStart => HasNoGoal || Goal?.CanStart == true;
    public bool CanFinish => Goal is { IsFinished: false } && owner.Lists.Playthrough.FindCard(Item.Id)?.Goal?.CanFinish() == true;
    public ObservableCollection<IncludedViewModel> Includes { get; } = [];
    public bool HasIncludes => Includes.Count > 0;
    /// <summary>The notes that link to it. With a goal, that shows them.</summary>
    public ObservableCollection<MentionViewModel> Mentions { get; } = [];
    public bool HasMentions => Mentions.Count > 0;
    public string Standing { get; private set; } = "";
    public string? Notes => Item.Notes;
    public bool HasNotes => Notes is not null;
    public string NotesText => HasNotes ? "Edit notes" : "Add notes";
    public string? Highlighted => (Item as WebPageCard)?.Text;
    public bool HasHighlighted => Highlighted is not null;
    public bool IsPage => Item.Kind == ReferenceKind.Page;

    /// <summary>A web page card shows the website itself rather than its notes page, as when it's added beside others.</summary>
    [ObservableProperty, NotifyPropertyChangedFor(nameof(ShowsNotesPage)), NotifyPropertyChangedFor(nameof(SiteSwitchText))] private bool showsSite;

    public bool ShowsNotesPage => IsPage && !ShowsSite;
    public bool CanSwitchSite => IsPage && !IsSidebarPage;
    public string SiteSwitchText => ShowsSite ? "Notes" : "Website";

    /// <summary>Between the website and its notes page.</summary>
    [RelayCommand] private void SwitchSite() => ShowsSite = CanSwitchSite ? !ShowsSite : ShowsSite;
    public string? Address => (Item as WebPageCard)?.Url;
    public bool IsPinned => owner.IsPinned(Item);
    public string PinText => IsPinned ? "Take out of the sidebar" : "Pin to the sidebar";
    /// <summary>A picture, table or text keeps the room unless there's something to show below it.</summary>
    public bool ShowsBelow => !IsPage && (HasGoal || HasNotes || HasIncludes || HasMentions);

    private void ReadGoal()
    {
        var goal = owner.Lists.Playthrough.FindCard(Item.Id)?.Goal;
        if (goal is null) (goalScreen, Goal) = (null, null);
        else
        {
            if (goalScreen?.File != goal.List.Definition.File) goalScreen = new ListScreenViewModel(owner.Lists, goal.List);
            goalScreen!.Update(goal.List);
            Goal = goalScreen.Goals.FirstOrDefault(e => Names.Same(e.Title, goal.Definition.Title));
        }
        // With a goal, that shows what's included.
        if (Goal is null && owner.Lists.Playthrough.FindCard(Item.Id) is { } card)
            IncludedViewModel.Sync(Includes, IncludedViewModel.For(owner.Lists, card));
        else Includes.Clear();
        Rows.Keep(Mentions, Goal is null ? owner.Lists.MentionsOf(Item) : [], m => m.Shows);
        var place = goal is null ? null : goal.Place switch
        {
            GoalPlace.Working => $"working on it in {goal.List.Definition.Name}",
            GoalPlace.Later => $"for later in {goal.List.Definition.Name}",
            GoalPlace.Finished => $"finished, in {goal.List.Definition.Name}",
            _ => $"in {goal.List.Definition.Name}",
        };
        Standing = string.Join(" · ", new[] { string.Join(", ", Item.Groups), place, Goal?.CountText is { } count ? $"{count}{(Goal.HasIncludes ? " in all" : "")}" : null }.Where(t => !string.IsNullOrEmpty(t)));
        OnPropertyChanged(string.Empty);
    }

    [RelayCommand] private void OpenWebPage() => owner.OpenWebPage(Item);
    [RelayCommand] private void OpenInBrowser() => owner.OpenInBrowser(Item);
    [RelayCommand] private void CopyLink() => owner.CopyLink(Item);
    [RelayCommand] private void OpenFile() => owner.OpenFile(Item);
    public bool CanOpenFile => owner.CanOpenFile(Item);
    public string EditLabel => IsPage ? "Title, group, tags and address..." : "Title, group, tags and source...";
    [RelayCommand] private Task Start() => owner.StartGoal(Item);
    [RelayCommand] private void Finish() => Goal?.ToggleDoneCommand.Execute(null);
    [RelayCommand] private void ShowInList() { if (Goal is not null) owner.Lists.ShowList(goalScreen!.File, Goal.Title); }
    [RelayCommand] private Task EditNotes() => owner.EditNotes(Item);
    [RelayCommand] private void RemoveHighlighted() => owner.RemoveText(Item);
    [RelayCommand] private Task Include() => owner.Include(Item);
    [RelayCommand] private Task ChoosePicture() => owner.ChoosePicture(Item);
    [RelayCommand] private void TakePictureAgain() => owner.TakePictureAgain(Item);
    [RelayCommand] private void RemovePicture() => owner.RemovePicture(Item);
    [RelayCommand] private void SwitchPin() => owner.SwitchPin(Item);

    private void Read()
    {
        string? wrong = null;
        switch (Item.Kind)
        {
            case ReferenceKind.Picture:
                var data = ReferenceFiles.Read(path);
                if (data.SameAs(pictureData)) break;
                var old = Picture;
                try { Picture = FilePreview.DecodePicture(data, WidestPicture); }
                catch (Exception) { Picture = null; }   // half copied, or not a picture after all
                old?.Dispose();
                pictureData = Picture is null ? null : data;
                if (Picture is null) wrong = "This picture can't be shown: it's damaged, too large, or of a kind Sidecar doesn't know.";
                break;
            case ReferenceKind.Page:
                break;
            case ReferenceKind.Table:
                Table!.Load(ReferenceFiles.Read(path));
                break;
            case ReferenceKind.Text:
                if (session is not null) CheckText();
                else Text = TextFile.Decode(ReferenceFiles.Read(path)).Text;
                break;
            default:
                wrong = $"Sidecar can't show {Path.GetExtension(Item.Location)} files. Pictures, .csv, .md and .txt work.";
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
            owner.Report($"Couldn't open {Item.Location}: {e.Message}");
            return;
        }
        TypedText = session.EditorText;
        IsEditing = true;
    }

    /// <summary>The editor should show this text: how, and which load it is, so typing into an older one is dropped.</summary>
    public event Action<string, EditorLoad, int>? EditorLoadRequested;

    private void LoadEditor(string shown, EditorLoad how)
    {
        if (IsMarkdown) EditorLoadRequested?.Invoke(shown, how, ++loadId);
    }

    /// <summary>The folder the text is in, which its pictures' links start from.</summary>
    public string TextFolder => Path.GetDirectoryName(path)!;

    /// <summary>Saves a picture pasted while typing and returns the Markdown that shows it, or null when it can't be pasted here.</summary>
    public string? PastePicture(byte[] data, int fromLoad)
    {
        if (!IsEditing || !IsMarkdown || fromLoad != loadId) return null;
        try { return PastedPictures.SaveBeside(path, data, owner.Today); }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException)
        {
            owner.Report($"Couldn't save the picture: {e.Message}");
            return null;
        }
    }

    /// <summary>For an editor that's new or came back empty.</summary>
    public void ResendToEditor()
    {
        if (IsEditing) LoadEditor(TypedText ?? "", EditorLoad.Focus);
        else LoadEditor(Text ?? "", EditorLoad.ReadOnly);
    }

    /// <summary>What was typed in the editor. Typing into an earlier load, or while reading, is dropped.</summary>
    public void OnEditorChanged(string typed, int fromLoad)
    {
        if (fromLoad != loadId || !IsEditing) return;
        typedInEditor = true;
        TypedText = typed;
        typedInEditor = false;
    }

    partial void OnTextChanged(string? value)
    {
        if (!IsEditing) LoadEditor(value ?? "", EditorLoad.ReadOnly);
    }

    partial void OnIsEditingChanged(bool value)
    {
        if (value) LoadEditor(TypedText ?? "", EditorLoad.Focus);
        else LoadEditor(Text ?? "", EditorLoad.ReadOnly);
    }

    partial void OnTypedTextChanged(string? value)
    {
        // Read again from its file, or after a copy was kept: the editor shows that too.
        if (!typedInEditor && IsEditing) LoadEditor(value ?? "", EditorLoad.KeepPlace);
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
    [RelayCommand] private void AddAnother() => owner.PickAnother();
    [RelayCommand] private void ClosePane() => owner.ClosePane(this);

    /// <summary>The reference material it's open in, for what concerns all that's open, such as how many panes there are.</summary>
    public ReferenceViewModel Reference => owner;

    /// <summary>Its groups in a line, for the menu of a pane too narrow to show them.</summary>
    public string? GroupsText => Item.Groups.Count == 0 ? null : "In " + string.Join(", ", Item.Groups);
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
