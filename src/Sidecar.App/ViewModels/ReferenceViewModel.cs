using System.Collections.ObjectModel;
using System.ComponentModel;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using Sidecar.App.Services;
using Sidecar.Core.Config;
using Sidecar.Core.IO;
using Sidecar.Core.Lists;
using Sidecar.Core.Notes;
using Sidecar.Core.Reference;
using Sidecar.Core.Search;
using Sidecar.Core.Yaml;

namespace Sidecar.App.ViewModels;

/// <summary>
/// The game's reference material: the cards, what narrows them, and the item that's open.
/// Every change is written right away, then everything is read again and the cards are updated in place.
/// </summary>
/// <param name="here">The web page open in Sidecar, which is likely where something copied came from.</param>
public sealed partial class ReferenceViewModel(Action<string> report, Action<ListLink> openLink, Func<ListLink?> here, IRecycleBin recycleBin, Func<DateTime> clock) : ObservableObject
{
    private readonly Dictionary<string, (DateTime Changed, long Size, FilePreview Preview)> previews = new(StringComparer.OrdinalIgnoreCase);
    private readonly List<ReferenceCardViewModel> all = [];
    private GameEntry? game;
    private string? group;   // the one picked: null is all of them, "" is no group
    private ReferenceKind? kind;
    private string? lastGroup;
    private IReadOnlyList<FileChange>? undo;
    private int round;

    public IDialogs? Dialogs { get; set; }

    /// <summary>Something was opened or changed here.</summary>
    public event Action? Used;

    public ObservableCollection<ReferenceCardViewModel> Cards { get; } = [];
    public ObservableCollection<FilterChipViewModel> GroupChips { get; } = [];
    public ObservableCollection<FilterChipViewModel> KindChips { get; } = [];

    /// <summary>The collection, or an item of it, is in the center of the window.</summary>
    [ObservableProperty] private bool isOpen;
    [ObservableProperty, NotifyPropertyChangedFor(nameof(ShowsCards))] private ReferenceItemViewModel? opened;
    [ObservableProperty] private string? filter = "";
    [ObservableProperty] private string? notice;
    [ObservableProperty] private bool canUndo;
    [ObservableProperty] private string? problems;

    public bool ShowsCards => Opened is null;
    public string? CountText => all.Count == 0 ? null : all.Count.ToString();
    public bool IsReadable { get; private set; } = true;
    public bool IsEmpty => all.Count == 0 && IsReadable;
    public bool HasItems => all.Count > 0;
    public bool NoMatches => HasItems && Cards.Count == 0;
    public bool HasChips => GroupChips.Count + KindChips.Count > 0;
    public bool CanRenameGroup => !string.IsNullOrEmpty(group);
    public string FilterHint => $"Find in {all.Count} {(all.Count == 1 ? "thing" : "things")}, also inside tables and text";
    public IReadOnlyList<string> Unlisted => all.Where(c => !c.Item.IsListed).Select(c => c.Item.File!).ToList();
    private List<string> Groups => all.SelectMany(c => c.Item.Groups).DistinctBy(Names.Key).Order(StringComparer.CurrentCultureIgnoreCase).ToList();

    private ReferenceFiles? Files => game is null ? null : new ReferenceFiles(game.FolderPath, recycleBin);

    internal void Report(string text) => report(text);

    // ---- reading ----

    public void Show(GameEntry? entry)
    {
        entry = entry?.Config is null ? null : entry;
        if (!string.Equals(entry?.FolderPath, game?.FolderPath, StringComparison.OrdinalIgnoreCase))
        {
            Close();
            ClearNotice();
            all.Clear();
            previews.Clear();
            (group, kind, lastGroup) = (null, null, null);
            Filter = "";
        }
        game = entry;
        Reload();
    }

    /// <summary>Done once the cards have their contents.</summary>
    public Task Reading { get; private set; } = Task.CompletedTask;

    public void Reload()
    {
        ReferenceCollection found;
        try { found = Files?.Load() ?? new ReferenceCollection([], []); }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException)
        {
            report($"Couldn't read this game's reference material: {e.Message}");   // keep showing what was read before
            return;
        }
        IsReadable = found.Readable;
        Problems = found.Problems.Count == 0 ? null : string.Join("\n", found.Problems);

        var old = all.ToList();
        all.Clear();
        foreach (var item in found.Items)
        {
            // The same file, or the same entry for a page, keeps its card.
            var card = old.FirstOrDefault(c => item.File is null ? c.Item.IsSameEntry(item) : string.Equals(c.Item.File, item.File, StringComparison.OrdinalIgnoreCase));
            if (card is null) card = new ReferenceCardViewModel(this, item);
            else old.Remove(card);
            card.Update(item);
            all.Add(card);
        }
        // With an index that can't be read there are no cards, but what's open and being typed in stays.
        if (Opened is { } open && found.Readable)
        {
            if (CardFor(open.Item.File!) is { } still) open.Refresh(still.Item);
            else CloseItem();
        }
        ShowCards();
        Reading = ReadPreviews(++round);
    }

    private ReferenceCardViewModel? CardFor(string file) => all.FirstOrDefault(c => string.Equals(c.Item.File, file, StringComparison.OrdinalIgnoreCase));

    private async Task ReadPreviews(int mine)
    {
        if (Files is not { } files) return;
        foreach (var card in all.Where(c => c.Item.File is not null).ToList())
        {
            var path = files.PathOf(card.Item.File!);
            var info = new FileInfo(path);
            if (!info.Exists) { card.Show(null); continue; }
            if (!previews.TryGetValue(path, out var known) || known.Changed != info.LastWriteTimeUtc || known.Size != info.Length)
            {
                var read = await Task.Run(() => FilePreview.Read(path));
                if (mine != round) return;   // everything is being read again, or it's another game
                previews[path] = known = (info.LastWriteTimeUtc, info.Length, read);
            }
            card.Show(known.Preview);
        }
        if (!string.IsNullOrWhiteSpace(Filter)) ShowCards();   // contents count for the search box
    }

    private void ShowCards()
    {
        // A group or kind that nothing has anymore would hide everything.
        if (group is not null && !all.Any(c => InGroup(c, group))) group = null;
        if (kind is not null && all.All(c => c.Item.Kind != kind)) kind = null;

        var words = SearchIndex.WordsIn(Filter ?? "");
        Rows.Sync(Cards, all.Where(c => InGroup(c, group) && (kind is null || c.Item.Kind == kind) && c.Matches(words)).ToList(), ReferenceEquals, c => c, (_, _) => { });

        FilterChipViewModel GroupChip(string name, string? of) =>
            new(name, all.Count(c => InGroup(c, of)), group is null ? of is null : of is not null && Names.Same(of, group), () => Pick(of, kind));
        var groups = Groups.Select(g => GroupChip(g, g)).ToList();
        if (groups.Count > 0)
        {
            groups.Insert(0, GroupChip("All", null));
            if (all.Any(c => c.Item.Groups.Count == 0)) groups.Add(GroupChip("No group", ""));
        }
        Rows.Keep(GroupChips, groups, c => c.Shows);

        var kinds = all.Select(c => c.Item.Kind).Distinct().Order().ToList();
        Rows.Keep(KindChips, kinds.Count < 2 ? [] : kinds.Select(k => new FilterChipViewModel(NameOf(k), null, kind == k, () => Pick(group, kind == k ? null : k))).ToList(), c => c.Shows);
        foreach (var name in new[] { nameof(CountText), nameof(IsReadable), nameof(IsEmpty), nameof(HasItems), nameof(NoMatches), nameof(HasChips), nameof(CanRenameGroup), nameof(FilterHint) }) OnPropertyChanged(name);
    }

    private static bool InGroup(ReferenceCardViewModel card, string? group) =>
        group is null || (group.Length == 0 ? card.Item.Groups.Count == 0 : card.Item.Groups.Any(g => Names.Same(g, group)));

    private static string NameOf(ReferenceKind kind) => kind switch
    {
        ReferenceKind.Picture => "Pictures",
        ReferenceKind.Page => "Web pages",
        ReferenceKind.Table => "Tables",
        ReferenceKind.Text => "Text",
        _ => "Other files",
    };

    private void Pick(string? ofGroup, ReferenceKind? ofKind)
    {
        (group, kind) = (ofGroup, ofKind);
        ShowCards();
    }

    partial void OnFilterChanged(string? value) => ShowCards();

    // ---- opening ----

    public void Open() => IsOpen = true;

    /// <summary>Leaves the center to something else. What narrowed the cards stays, to come back to.</summary>
    public void Close()
    {
        CloseItem();
        IsOpen = false;
    }

    /// <summary>Saves what's being typed, before the window closes or the game's folder is renamed.</summary>
    public void Flush() => Opened?.Flush();

    public void CloseItem()
    {
        var old = Opened;
        Opened = null;
        old?.Close();
    }

    /// <param name="at">The row or line to bring into view.</param>
    public void OpenItem(ReferenceItem item, int? at = null)
    {
        if (item.File is null)
        {
            openLink(new ListLink(item.Name, item.Url!));
            return;
        }
        if (Files is not { } files) return;
        CloseItem();
        Open();
        var screen = new ReferenceItemViewModel(this, item, files.PathOf(item.File));
        Opened = screen;
        Used?.Invoke();
        if (at is not { } place) return;
        if (screen.Table is { } table) table.Show(place); else screen.Line = place;
    }

    /// <summary>Opens the item with that file, or the collection when there's none anymore.</summary>
    public void OpenFile(string file, int? at)
    {
        if (CardFor(file) is { } card) OpenItem(card.Item, at);
        else Open();
    }

    public void OpenSource(ReferenceItem item) { if (item.Source is { } source) OpenAddress(source); }

    public void OpenAddress(string url) { if (GameLibrary.IsWebUrl(url)) openLink(new ListLink(null, url)); }

    // ---- changing ----

    /// <summary>Makes a change and reads everything again, saying what was done with a way back.</summary>
    private bool Do(Func<ReferenceFiles, IReadOnlyList<FileChange>> change, string? said)
    {
        if (Files is not { } files) return false;
        var worked = false;
        try
        {
            var done = change(files);
            (Notice, undo, CanUndo) = said is null ? (null, null, false) : (said, done, true);
            worked = true;
        }
        catch (GameChangedException) { report("That changed outside Sidecar, so nothing was done. It's been read again; try again."); }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException or ArgumentException or YamlPatchException or OperationCanceledException or Win32Exception) { report(e.Message); }
        Reload();
        if (worked) Used?.Invoke();
        return worked;
    }

    [RelayCommand]
    private void Undo()
    {
        if (undo is not { } done) return;
        Flush();
        Do(f =>
        {
            f.Undo(done);
            return [];
        }, null);
    }

    [RelayCommand]
    private void ClearNotice() => (Notice, undo, CanUndo) = (null, null, false);

    /// <summary>Asks what to call it, then adds what was copied or picked. False when it was called off or didn't work.</summary>
    public async Task<bool> Add(IReadOnlyList<PasteChoice> choices, string? title = null, bool fromHere = true)
    {
        if (game is not { } to || Dialogs is null || choices.Count == 0) return false;
        if (choices.Count == 1 && !CanKeep(choices[0])) return false;
        var page = fromHere ? here() : null;
        var known = choices[0].Url is { } url ? all.FirstOrDefault(c => c.Item.File is null && SameAddress(c.Item.Url, url)) : null;
        var form = new ReferenceForm("Add to reference", choices, title ?? choices[0].Suggestion ?? page?.Label ?? "", GroupToOffer(), page?.Url, Groups,
            known is null ? null : $"This page is already here, as \"{known.Name}\". You can add it again.") { HasSource = choices.Any(c => c.Url is null) };
        if (await Dialogs.EditReference(form) is not { } answer || game?.FolderPath != to.FolderPath) return false;

        var choice = choices[answer.Choice];
        if (!CanKeep(choice)) return false;
        var today = DateOnly.FromDateTime(clock());
        if (!Do(f => choice.Url is { } address ? f.AddPage(answer.Title, answer.Group, address, today) : f.AddFile(answer.Title, answer.Group, choice.Extension, choice.Data, answer.Source, today).Done,
            $"Added \"{Names.Clean(answer.Title)}\"")) return false;
        lastGroup = answer.Group ?? "";
        // What was just added should be in view.
        if (Cards.Count > 0 && ReferenceEquals(Cards[0], all[0])) return true;
        (group, kind) = (null, null);
        Filter = "";
        ShowCards();
        return true;
    }

    private static bool SameAddress(string? one, string? other) =>
        Uri.TryCreate(one, UriKind.Absolute, out var a) && Uri.TryCreate(other, UriKind.Absolute, out var b) && a.AbsoluteUri == b.AbsoluteUri;

    /// <summary>Says so when it's a picture that couldn't be shown afterwards.</summary>
    private bool CanKeep(PasteChoice choice)
    {
        if (choice.Kind != ReferenceKind.Picture) return true;
        if (ImageSize.Of(choice.Data) is not { } size) report("That isn't a picture Sidecar can show.");
        else if (size.Width * size.Height > ImageSize.MostPixels) report($"That picture is too large ({size.Width} by {size.Height}).");
        else return true;
        return false;
    }

    /// <summary>The group that's in view, else the one last used: things tend to be added a few at a time.</summary>
    private string GroupToOffer() => !string.IsNullOrEmpty(group) ? group : lastGroup ?? all.FirstOrDefault(c => c.Item.IsListed)?.Item.Groups.FirstOrDefault() ?? "";

    [RelayCommand]
    private async Task AddFiles()
    {
        if (Dialogs is null) return;
        foreach (var path in await Dialogs.PickReferenceFiles("Add to reference", several: true)) await AddFile(path);
    }

    /// <summary>Adds a copy of a file; the one it came from stays where it is.</summary>
    public async Task AddFile(string path)
    {
        if (ChoiceFor(path) is { } choice) await Add([choice], Path.GetFileNameWithoutExtension(path), fromHere: false);
    }

    private PasteChoice? ChoiceFor(string path)
    {
        try
        {
            var data = ReferenceFiles.Read(path);
            var extension = ImageFile.ExtensionOf(data) ?? Path.GetExtension(path).ToLowerInvariant();   // a picture's name often lies
            var isPicture = ImageFile.ExtensionOf(data) is not null;
            if (ReferenceItem.KindOf(extension) is var found && found != ReferenceKind.Other && found == ReferenceKind.Picture == isPicture) return new PasteChoice(found, extension, data);
            report($"Sidecar can't show {Path.GetFileName(path)}. Pictures, .csv, .md and .txt files work.");
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException) { report($"Couldn't read {Path.GetFileName(path)}: {e.Message}"); }
        return null;
    }

    public async Task Edit(ReferenceItem item)
    {
        if (Dialogs is null || game is not { } of) return;
        var form = new ReferenceForm("Edit", [], item.Name, string.Join(", ", item.Groups), item.Source, Groups) { CanGroup = item.Groups.Count < 2, HasSource = item.File is not null };
        if (await Dialogs.EditReference(form) is not { } answer || game?.FolderPath != of.FolderPath) return;
        Do(f => f.Update(item, answer.Title, answer.Group, item.File is null ? item.Source : answer.Source), $"Changed \"{Names.Clean(answer.Title)}\"");
    }

    public void Delete(ReferenceItem item)
    {
        if (item.File is not null && Opened?.Item.File == item.File) CloseItem();
        Do(f => f.Delete(item), $"Deleted \"{item.Name}\"");
    }

    public void Reattach(ReferenceItem item, string file)
    {
        if (Do(f => f.Reattach(item, file), $"\"{item.Name}\" is {file} now")) OpenFile(file, null);
    }

    public async Task ReplaceWithFile(ReferenceItem item)
    {
        if (Dialogs is null || game is not { } of) return;
        var picked = await Dialogs.PickReferenceFiles($"Replace \"{item.Name}\"", several: false);
        if (picked.Count > 0 && game?.FolderPath == of.FolderPath) ReplaceWithFile(item, picked[0]);
    }

    public void ReplaceWithFile(ReferenceItem item, string path) { if (ChoiceFor(path) is { } choice) Replace(item, choice); }

    /// <summary>Puts other contents in an item's place, keeping its title and group.</summary>
    public void Replace(ReferenceItem item, PasteChoice choice)
    {
        if (choice.Url is not null) { report("A web address can't take the place of a file. Add it as an item of its own."); return; }
        if (!CanKeep(choice)) return;
        Flush();
        IReadOnlyList<FileChange> done = [];
        if (!Do(f => done = f.Replace(item, choice.Extension, choice.Data), $"Replaced \"{item.Name}\"")) return;
        // Of another kind, it has another file now, and what was open closed with the old one.
        if (Opened is null && done.FirstOrDefault(c => c.After is not null && Path.GetFileName(c.Path) != ReferenceFiles.IndexName) is { } file) OpenFile(Path.GetFileName(file.Path), null);
    }

    internal bool Save(string file, byte[] before, byte[] after) => Do(f => f.Save(file, before, after), $"Changed \"{CardFor(file)?.Name ?? file}\"");

    [RelayCommand]
    private async Task RenameGroup()
    {
        if (string.IsNullOrEmpty(group) || Dialogs is null) return;
        var from = group;
        if (await Dialogs.AskText("Rename group", "New name:", from) is not { } to || to == from) return;
        if (Do(f => f.RenameGroup(from, to), $"Renamed {from} to {Names.Clean(to)}")) Pick(Names.Clean(to), kind);
    }
}
