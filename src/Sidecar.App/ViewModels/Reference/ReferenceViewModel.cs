using System.Collections.ObjectModel;
using System.ComponentModel;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using CommunityToolkit.Mvvm.Messaging;
using Sidecar.App.Services;
using Sidecar.App.Services.Dialogs;
using Sidecar.App.Services.Pictures;
using Sidecar.App.ViewModels.Lists;
using Sidecar.App.ViewModels.Messages;
using Sidecar.Core.Config;
using Sidecar.Core.IO;
using Sidecar.Core.Lists;
using Sidecar.Core.Lists.Goals;
using Sidecar.Core.Lists.Lookups;
using Sidecar.Core.Notes;
using Sidecar.Core.Reference;
using Sidecar.Core.Search;
using Sidecar.Core.Yaml;

namespace Sidecar.App.ViewModels.Reference;

/// <summary>
/// The game's reference material: the cards, what narrows them, and the item that's open.
/// Every change is written right away, then everything is read again and the cards are updated in place.
/// </summary>
public sealed partial class ReferenceViewModel : ObservableObject, ITellsWhatHappened, IRecipient<CardWanted>
{
    private readonly NowPlaying nowPlaying;
    private readonly GamePages pages;
    private readonly StatusLine status;
    private readonly IMessenger messenger;
    private readonly IRecycleBin recycleBin;
    private readonly Func<DateTime> clock;
    private readonly Dictionary<string, (DateTime Changed, long Size, FilePreview Preview)> previews = new(StringComparer.OrdinalIgnoreCase);
    private readonly List<ReferenceCardViewModel> all = [];
    private ReadableGame? game;
    private string? group;   // the one picked: null is all of them, "" is no group
    private ReferenceKind? kind;
    private readonly List<string> tags = [];   // the ones picked: a card has to have them all
    private string? lastGroup;

    /// <summary>The file the last card added was given, if it was a file.</summary>
    private string? lastFile;
    private IReadOnlyList<FileChange>? undo;
    private Action? undoRename;   // in place of undo: links that were typed since follow too
    private int round;

    /// <param name="nowPlaying">The open game and playthrough, where the goals for cards are. This reads again whenever they do.</param>
    /// <param name="pages">The game's pages, whose picked one is likely where something copied came from.</param>
    /// <param name="status">The line at the bottom of the window, for what went wrong.</param>
    /// <param name="messenger">The window's messages: what this asks of the others, and what they ask of it.</param>
    /// <param name="lists">For a card's goal on its own page: its list's editing, what it includes, and the notes that mention it.</param>
    /// <param name="desktop">The clipboard, and the programs outside Sidecar that open web pages and files.</param>
    /// <param name="pictures">The pictures taken of web pages, for cards that have none of their own.</param>
    /// <param name="layout">The window as it was left: what each game's cards were under headings by.</param>
    public ReferenceViewModel(NowPlaying nowPlaying, GamePages pages, StatusLine status, IMessenger messenger, IRecycleBin recycleBin, Func<DateTime> clock,
        ListsViewModel lists, IDesktop desktop, IQuestions questions, IFilePickers filePickers, IReferenceDialogs referenceDialogs, IGoalDialogs goalDialogs, PagePictures pictures, WindowLayout layout)
    {
        (this.nowPlaying, this.pages, this.status, this.messenger, this.recycleBin, this.clock) = (nowPlaying, pages, status, messenger, recycleBin, clock);
        Lists = lists;
        (this.desktop, this.questions, this.filePickers, this.referenceDialogs, this.goalDialogs, this.pictures) = (desktop, questions, filePickers, referenceDialogs, goalDialogs, pictures);
        SectionsOf = new(layout.Sections ?? new Dictionary<string, string>(), StringComparer.OrdinalIgnoreCase);
        nowPlaying.Reloaded += Reload;   // it watches the whole game folder
        Panes.Changed += PlacePanes;
        messenger.RegisterAll(this);
    }

    /// <summary>The game's lists, for a card's goal on its own page.</summary>
    public ListsViewModel Lists { get; }

    private readonly IDesktop desktop;
    private readonly IQuestions questions;
    private readonly IFilePickers filePickers;
    private readonly IReferenceDialogs referenceDialogs;
    private readonly IGoalDialogs goalDialogs;

    public event Action<string, bool>? Said;


    public ObservableCollection<ReferenceCardViewModel> Cards { get; } = [];
    /// <summary>The same cards under headings. One in several groups is under each.</summary>
    public ObservableCollection<ReferenceSectionViewModel> Sections { get; } = [];
    private readonly HashSet<string> openedUp = [];

    /// <summary>What each game's cards are under headings by, by the game's folder.</summary>
    public Dictionary<string, string> SectionsOf { get; set; } = new(StringComparer.OrdinalIgnoreCase);

    public SectionsBy By
    {
        get => game is not null && SectionsOf.TryGetValue(game.FolderName, out var by) && Enum.TryParse<SectionsBy>(by, out var known) ? known : SectionsBy.Group;
        set
        {
            if (game is null) return;
            SectionsOf[game.FolderName] = value.ToString();
            ShowCards();
            messenger.Send(new ScreenUsed());
        }
    }
    public string ByText => By switch { SectionsBy.Kind => "By kind", SectionsBy.None => "No sections", _ => "By group" };

    public ObservableCollection<FilterChipViewModel> GroupChips { get; } = [];
    public ObservableCollection<FilterChipViewModel> KindChips { get; } = [];
    public ObservableCollection<FilterChipViewModel> TagChips { get; } = [];

    /// <summary>The collection, or an item of it, is in the center of the window.</summary>
    [ObservableProperty] private bool isOpen;

    /// <summary>All of Reference is shown while panes are open, to add more to them.</summary>
    [ObservableProperty, NotifyPropertyChangedFor(nameof(ShowsCards)), NotifyPropertyChangedFor(nameof(ShowsPanes))] private bool showsAll;
    [ObservableProperty] private string? filter = "";
    [ObservableProperty] private string? notice;
    [ObservableProperty] private bool canUndo;
    [ObservableProperty] private string? problems;

    public bool ShowsCards => !HasPanes || ShowsAll;
    public bool ShowsPanes => HasPanes && !ShowsAll;

    /// <summary>What's open, as panes to look at together.</summary>
    public PaneLayout<ReferenceItemViewModel> Panes { get; } = new();

    public bool HasPanes => Panes.Root is not null;

    /// <summary>More than one pane is open, so each has a bar to drag it by and closes on its own.</summary>
    public bool HasSeveral => Panes.Panes.Count > 1;
    public string PanesText => $"Open ({Panes.Panes.Count})";
    public string? CountText => all.Count == 0 ? null : all.Count.ToString();
    public bool IsReadable { get; private set; } = true;
    public bool IsEmpty => all.Count == 0 && IsReadable;
    public bool HasItems => all.Count > 0;
    public bool NoMatches => HasItems && Cards.Count == 0;
    public bool HasChips => GroupChips.Count + KindChips.Count > 0;
    public bool HasTagChips => TagChips.Count > 0;
    public bool CanRenameTag => tags.Count == 1;
    public bool CanRenameGroup => !string.IsNullOrEmpty(group);
    public string FilterHint => $"Find in {all.Count} {(all.Count == 1 ? "thing" : "things")}, also inside tables and text";
    public IReadOnlyList<string> Unlisted => all.Select(c => c.Item).OfType<FileCard>().Where(file => !file.IsListed).Select(file => file.File).ToList();
    private List<string> Groups => all.SelectMany(c => c.Item.Groups).DistinctBy(Names.Key).Order(StringComparer.CurrentCultureIgnoreCase).ToList();

    private List<string> Tags => all.SelectMany(c => c.Item.Tags).DistinctBy(Names.Key).Order(StringComparer.CurrentCultureIgnoreCase).ToList();

    private ReferenceFiles? Files => game is null ? null : new ReferenceFiles(game.FolderPath, recycleBin);

    internal void Report(string text) => status.Message = text;

    internal DateOnly Today => DateOnly.FromDateTime(clock());

    /// <summary>The web page picked in the sidebar, which is likely where something copied came from.</summary>
    private ListLink? FindPageHere() => pages.Selected is { IsCard: false } page ? new ListLink(page.Title, page.Current.AbsoluteUri) : null;

    // ---- reading ----

    public void Show(GameEntry? entry)
    {
        // A game whose game.yaml can't be read shows as no game.
        var shown = entry as ReadableGame;
        if (!string.Equals(shown?.FolderPath, game?.FolderPath, StringComparison.OrdinalIgnoreCase))
        {
            CloseItem();
            Close();
            ClearNotice();
            all.Clear();
            previews.Clear();
            (group, kind, lastGroup) = (null, null, null);
            tags.Clear();
            Filter = "";
            openedUp.Clear();
        }
        game = shown;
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
            status.Message = $"Couldn't read this game's reference material: {e.Message}";   // keep showing what was read before
            return;
        }
        IsReadable = found.Readable;
        Problems = found.Problems.Count == 0 ? null : string.Join("\n", found.Problems);

        var old = all.ToList();
        all.Clear();
        var kept = new ReferenceCardViewModel?[found.Items.Count];
        // The same file, or the same entry for a page, keeps its card; then a page that's still much the same.
        foreach (var match in new Func<ReferenceItem, ReferenceItem, bool>[]
        {
            (was, now) => now is FileCard nowFile ? was is FileCard wasFile && string.Equals(wasFile.File, nowFile.File, StringComparison.OrdinalIgnoreCase) : was.IsSameEntry(now),
            (was, now) => was is WebPageCard && now is WebPageCard && Same(was.Id, now.Id),
            (was, now) => was is WebPageCard wasPage && now is WebPageCard nowPage && wasPage.Url == nowPage.Url && was.Name == now.Name,
            (was, now) => was is WebPageCard wasPage && now is WebPageCard nowPage && (wasPage.Url == nowPage.Url || was.Name == now.Name),
        })
            for (var i = 0; i < kept.Length; i++)
                if (kept[i] is null && old.FirstOrDefault(c => match(c.Item, found.Items[i])) is { } same)
                {
                    kept[i] = same;
                    old.Remove(same);
                }
        for (var i = 0; i < kept.Length; i++)
        {
            var card = kept[i] ?? new ReferenceCardViewModel(this, found.Items[i]);
            card.Update(found.Items[i]);
            all.Add(card);
        }
        // With an index that can't be read there are no cards, but what's open and being typed in stays.
        if (found.Readable)
            foreach (var view in ReferencePanes.Select(p => p.Item).ToList())
            {
                if (shownCards.GetValueOrDefault(view) is { } card && all.Contains(card)) view.Refresh(card.Item);
                else ClosePane(view);
            }
        ShowCards();
        Reading = ReadPreviews(++round);
    }

    private readonly Dictionary<ReferenceItemViewModel, ReferenceCardViewModel?> shownCards = [];   // the card each pane shows

    private ReferenceCardViewModel? CardFor(string file) => all.FirstOrDefault(c => c.Item is FileCard card && string.Equals(card.File, file, StringComparison.OrdinalIgnoreCase));

    // ---- pictures of web pages ----

    private readonly PagePictures pictures;

    private string? PathOfPreview(ReferenceFiles files, ReferenceItem item) => item switch
    {
        FileCard card => files.PathOf(card.File),
        { Picture: ReferenceItem.NoPicture } => null,
        { Picture: { } chosen } when Path.GetFileName(chosen) == chosen => files.PathOfPicture(chosen),
        WebPageCard page => pictures.FindPicture(page.Url),
        _ => null,
    };

    /// <summary>Whether a picture should be taken of a page: how often it was asked for again, or null when no card needs one.</summary>
    public int? PictureWanted(string address) => all.Any(c => c.Item is WebPageCard { Picture: null } page && PagePictures.RemoveTextFragment(page.Url) == PagePictures.RemoveTextFragment(address))
        && (pictures.FindPicture(address) is null || pictures.IsOutdated(address)) ? pictures.CountAskedAgain(address) : null;

    /// <summary>Shows pictures that were just taken.</summary>
    public void ShowPictures() => Reading = ReadPreviews(++round);

    public async Task ChoosePicture(ReferenceItem item)
    {
        if (game is not { } of || await filePickers.PickPicture($"A picture for {item.Name}") is not { } path || game?.FolderPath != of.FolderPath) return;
        byte[] data;
        try { data = ReferenceFiles.Read(path); }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException)
        {
            status.Message = $"Couldn't read {Path.GetFileName(path)}: {e.Message}";
            return;
        }
        if (ImageFile.ExtensionOf(data) is not { } extension || !CanKeep(new PasteChoice(ReferenceKind.Picture, extension, data))) { status.Message = "That isn't a picture Sidecar can show."; return; }
        Do(f => f.SetPicture(item, extension, data), $"Changed the picture of \"{item.Name}\"");
    }

    public void RemovePicture(ReferenceItem item) => Do(f => f.SetPicture(item, ReferenceItem.NoPicture), $"\"{item.Name}\" has no picture now");

    /// <summary>Opens the page, where a new picture is taken once it has settled.</summary>
    public void TakePictureAgain(ReferenceItem item)
    {
        // Only a web page's picture is taken.
        if (item is not WebPageCard page) return;
        if (page.Picture is not null && !Do(f => f.SetPicture(page, null), $"Sidecar takes the picture of \"{page.Name}\" again")) return;
        pictures.ForgetPicture(page.Url);
        ShowPictures();
        OpenWebPage(item);
    }

    private async Task ReadPreviews(int mine)
    {
        if (Files is not { } files) return;
        foreach (var card in all.ToList())
        {
            if (PathOfPreview(files, card.Item) is not { } path) { card.Show(null); continue; }
            var info = new FileInfo(path);
            if (!info.Exists) { card.Show(null); continue; }
            if (!previews.TryGetValue(path, out var known) || known.Changed != info.LastWriteTimeUtc || known.Size != info.Length)
            {
                var read = await Task.Run(() => FilePreview.ReadPreview(path));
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

        bool Fits(ReferenceCardViewModel c) => InGroup(c, group) && (kind is null || c.Item.Kind == kind);
        tags.RemoveAll(t => !all.Any(c => Fits(c) && HasTag(c, t)));

        var words = SearchIndex.WordsIn(Filter ?? "");
        Rows.Sync(Cards, all.Where(c => Fits(c) && tags.All(t => HasTag(c, t)) && c.Matches(words)).ToList(), ReferenceEquals, c => c, (_, _) => { });

        ShowSections(words.Count > 0);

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
        // Only tags that leave something to see, counted as they'd narrow what's in view.
        var inView = all.Where(c => Fits(c) && tags.All(t => HasTag(c, t))).ToList();
        Rows.Keep(TagChips, Tags.Select(t => (Tag: t, IsOn: tags.Any(p => Names.Same(p, t)), Count: inView.Count(c => HasTag(c, t)))).Where(t => t.IsOn || t.Count > 0)
            .Select(t => new FilterChipViewModel(t.Tag, t.Count, t.IsOn, () => PickTag(t.Tag))).ToList(), c => c.Shows);
        foreach (var name in new[] { nameof(HasTagChips), nameof(CanRenameTag), nameof(CountText), nameof(IsReadable), nameof(IsEmpty), nameof(HasItems), nameof(NoMatches), nameof(HasChips), nameof(CanRenameGroup), nameof(FilterHint), nameof(ByText) }) OnPropertyChanged(name);
    }

    /// <param name="whole">Shows every card, however many a section has.</param>
    private void ShowSections(bool whole)
    {
        var found = new List<(string? Title, List<ReferenceCardViewModel> Cards)>();
        if (By == SectionsBy.Kind) found.AddRange(Cards.GroupBy(c => c.Item.Kind).OrderBy(g => g.Key).Select(g => ((string?)NameOf(g.Key), g.ToList())));
        else if (By == SectionsBy.Group && Groups.Count > 0)
        {
            foreach (var name in Groups.Where(g => group is null || Names.Same(g, group))) found.Add((name, Cards.Where(c => InGroup(c, name)).ToList()));
            found.Add(("No group", Cards.Where(c => InGroup(c, "")).ToList()));
        }
        else found.Add((null, Cards.ToList()));
        found.RemoveAll(s => s.Cards.Count == 0);
        Rows.Sync(Sections, found, (r, s) => r.Title == s.Title, s => new ReferenceSectionViewModel(s.Title, () =>
        {
            if (!openedUp.Remove(s.Title ?? "")) openedUp.Add(s.Title ?? "");
            ShowCards();
        }), (r, s) => r.Update(s.Cards, whole || found.Count == 1, openedUp.Contains(s.Title ?? "")));
    }

    private static bool InGroup(ReferenceCardViewModel card, string? group) =>
        group is null || (group.Length == 0 ? card.Item.Groups.Count == 0 : card.Item.Groups.Any(g => Names.Same(g, group)));

    private static bool HasTag(ReferenceCardViewModel card, string tag) => card.Item.Tags.Any(t => Names.Same(t, tag));

    private void PickTag(string tag)
    {
        if (tags.RemoveAll(t => Names.Same(t, tag)) == 0) tags.Add(tag);
        ShowCards();
    }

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

    /// <summary>Leaves the center to something else. What narrowed the cards, and what's open, stay to come back to.</summary>
    public void Close()
    {
        Flush();
        IsOpen = false;
    }

    /// <summary>
    /// Comes into the center: back to what's open, or from there to all of it. What's open stays open
    /// beside all of it, so a click here never loses an arrangement.
    /// </summary>
    public void Arrive()
    {
        if (IsOpen && ShowsPanes) ShowsAll = true;
        Open();
    }

    [RelayCommand] private void ShowAll() => ShowsAll = true;
    [RelayCommand] private void ShowPanes() => ShowsAll = false;
    [RelayCommand] private void CloseAll() => CloseItem();

    /// <summary>Saves what's being typed, before the window closes or the game's folder is renamed.</summary>
    public void Flush()
    {
        foreach (var pane in Panes.Panes) pane.Item.Flush();
    }

    /// <summary>Closes every pane, to show all of it.</summary>
    public void CloseItem()
    {
        var open = Panes.Panes.Select(p => p.Item).ToList();
        shownCards.Clear();
        Panes.Clear();
        ShowsAll = false;
        foreach (var view in open) view.Close();
    }

    /// <summary>Closes one pane; the rest take its room.</summary>
    public void ClosePane(ReferenceItemViewModel view)
    {
        if (Panes.Find(view) is not { } pane) return;
        Panes.Remove(pane);
        shownCards.Remove(view);
        view.Close();
    }

    /// <summary>Puts a pane on an edge of another, where it was dropped.</summary>
    public void MovePane(ReferenceItemViewModel view, ReferenceItemViewModel target, PaneEdge edge)
    {
        if (Panes.Find(view) is { } pane && Panes.Find(target) is { } onto) Panes.Move(pane, onto, edge);
    }

    /// <summary>Tells the screen and the cards, after the panes change.</summary>
    private void PlacePanes()
    {
        OnPropertyChanged(nameof(HasPanes));
        OnPropertyChanged(nameof(HasSeveral));
        OnPropertyChanged(nameof(PanesText));
        OnPropertyChanged(nameof(ShowsCards));
        OnPropertyChanged(nameof(ShowsPanes));
        foreach (var card in all) card.NoticePanes();
    }

    private ReferenceItemViewModel NewPane(ReferenceFiles files, ReferenceItem item)
    {
        var view = new ReferenceItemViewModel(this, item, files.PathOf((item as FileCard)?.File ?? ""));
        shownCards[view] = all.FirstOrDefault(c => ReferenceEquals(c.Item, item)) ?? all.FirstOrDefault(c => c.Item.IsSameEntry(item));
        return view;
    }

    /// <summary>Shows all of Reference, where a card clicked is added to what's open.</summary>
    public void PickAnother() => ShowsAll = true;

    /// <summary>A card clicked: added to what's open as a new column on the right, or else opened as itself.</summary>
    public void Choose(ReferenceItem item)
    {
        if (HasPanes) AddToView(item);
        else OpenItem(item);
    }

    /// <summary>Adds an item's own page as a new column at the right, or shows it where it's open already.</summary>
    public void AddToView(ReferenceItem item)
    {
        if (Files is not { } files) return;
        Open();
        if (FindPane(item) is null) Panes.AddRight(ShowingSite(NewPane(files, item)));
        ShowsAll = false;
        messenger.Send(new ScreenUsed());
    }

    /// <summary>Closes what's open and opens this on its own, as it would be in a pane: a web page card shows its website.</summary>
    public void OpenAlone(ReferenceItem item)
    {
        CloseItem();
        OpenOwnPage(item);
        if (FindPane(item) is { } pane) ShowingSite(pane.Item);
    }

    /// <summary>A web page card added to what's open shows the website itself.</summary>
    private static ReferenceItemViewModel ShowingSite(ReferenceItemViewModel screen)
    {
        screen.ShowsSite = screen.IsPage;
        return screen;
    }

    private ItemPane<ReferenceItemViewModel>? FindPane(ReferenceItem item) => ReferencePanes.FirstOrDefault(p => p.Item.Item.IsSameEntry(item));

    /// <summary>The panes showing Reference's own items, not pages from the sidebar.</summary>
    private IEnumerable<ItemPane<ReferenceItemViewModel>> ReferencePanes => Panes.Panes.Where(p => p.Item.IsReferenceItem);

    /// <summary>Adds a page from the sidebar to what's open, as a website, for as long as it's open; Reference keeps nothing of it.</summary>
    public void AddSidebarPage(string title, Uri address)
    {
        Open();
        var there = Panes.Panes.FirstOrDefault(p => p.Item.IsSidebarPage && p.Item.Address == address.AbsoluteUri);
        if (there is null) Panes.AddRight(new ReferenceItemViewModel(this, new WebPageCard(title, address.AbsoluteUri), "") { IsSidebarPage = true, ShowsSite = true });
        ShowsAll = false;
        messenger.Send(new ScreenUsed());
    }

    /// <summary>Opens the thing itself: a website, or else the picture, table or text. A web page card's goal and notes are on its own page.</summary>
    /// <param name="at">The row or line to bring into view.</param>
    public void OpenItem(ReferenceItem item, int? at = null)
    {
        if (item is WebPageCard) OpenWebPage(item);
        else OpenOwnPage(item, at);
    }

    /// <summary>Opens a web page card's website, at the text that was highlighted on it.</summary>
    public void OpenWebPage(ReferenceItem item)
    {
        if (item is not WebPageCard page) return;
        var address = page.Text is { } text ? TextFragment.For(page.Url, text) : page.Url;
        messenger.Send(new LinkWanted(new OpenedLink(new ListLink(page.Name, address))));
    }

    public void Receive(CardWanted message)
    {
        if (!OpenCard(message.Id) && message.OrElse is { } place) messenger.Send(place);
    }

    /// <summary>The window is told when this comes into the center or leaves it, before the views are, as it always was.</summary>
    protected override void OnPropertyChanged(PropertyChangedEventArgs e)
    {
        if (e.PropertyName == nameof(IsOpen) && IsOpen) messenger.Send(new CardOpened());
        else if (e.PropertyName == nameof(IsOpen)) messenger.Send(new CardClosed());
        base.OnPropertyChanged(e);
    }

    /// <summary>The item with a card id, if Reference has it.</summary>
    public ReferenceItem? FindItem(string id) => all.FirstOrDefault(c => Same(c.Item.Id, id))?.Item;

    /// <summary>Opens a card's own page. False when there's no such card.</summary>
    public bool OpenCard(string id)
    {
        if (FindItem(id) is not { } item) return false;
        OpenOwnPage(item);
        return true;
    }

    private static bool Same(string? a, string? b) => a is not null && string.Equals(a, b, StringComparison.OrdinalIgnoreCase);

    /// <summary>Opens the card that an address and title belong to, or else the address.</summary>
    /// <param name="inside">It was found in the card's notes or highlighted text, which are on its own page.</param>
    public void OpenFound(string title, string url, bool inside)
    {
        if ((all.FirstOrDefault(c => c.Item is WebPageCard page && page.Url == url && c.Name == title) ?? all.FirstOrDefault(c => c.Item is WebPageCard page && page.Url == url)) is { } card)
        {
            if (inside) OpenOwnPage(card.Item); else OpenItem(card.Item);
        }
        else messenger.Send(new LinkWanted(new OpenedLink(new ListLink(title, url))));
    }

    /// <summary>
    /// Opens an item's own page from elsewhere. Open already, it's shown where it is. Otherwise it takes the place
    /// of the one pane open, as browsing does, or is added as a new column at the right of several.
    /// </summary>
    public void OpenOwnPage(ReferenceItem item, int? at = null)
    {
        if (Files is not { } files) return;
        Open();
        ShowsAll = false;
        var screen = FindPane(item)?.Item;
        if (screen is null)
        {
            screen = NewPane(files, item);
            ShowIn(screen);
        }
        messenger.Send(new ScreenUsed());
        if (at is not { } place) return;
        if (screen.Table is { } table) table.Show(place); else screen.Line = place;
    }

    private void ShowIn(ReferenceItemViewModel screen)
    {
        if (HasSeveral)
        {
            Panes.AddRight(screen);
            return;
        }
        if (Panes.Root is not ItemPane<ReferenceItemViewModel> only)
        {
            Panes.Start(screen);
            return;
        }
        var old = only.Item;
        shownCards.Remove(old);
        Panes.Replace(only, screen);
        old.Close();
    }

    /// <summary>Opens the item with that file, or the collection when there's none anymore.</summary>
    public void OpenFile(string file, int? at)
    {
        if (CardFor(file) is { } card) OpenItem(card.Item, at);
        else Open();
    }

    public void OpenSource(ReferenceItem item) { if (item is FileCard { Source: { } source }) OpenAddress(source); }

    public void OpenInBrowser(ReferenceItem item) { if (item is WebPageCard page && GameLibrary.IsWebUrl(page.Url)) desktop.Open(new Uri(page.Url)); }

    public void CopyLink(ReferenceItem item)
    {
        if (item is not WebPageCard { Url: var url }) return;
        desktop.CopyText(url);
        Said?.Invoke("Copied the link", false);
    }

    /// <summary>Only what Sidecar shows itself: another file could be a program.</summary>
    public bool CanOpenFile(ReferenceItem item) => item is FileCard { IsMissing: false, Kind: not ReferenceKind.Other };
    public void OpenFile(ReferenceItem item) { if (CanOpenFile(item) && item is FileCard file && Files is { } files) desktop.Open(new Uri(files.PathOf(file.File))); }

    public void ShowInList(ReferenceItem item) { if (nowPlaying.Playthrough.FindCard(item.Id)?.Goal is { } goal) messenger.Send(new ListWanted(goal.List.Definition.File, goal.Definition.Title)); }

    public void OpenAddress(string url) { if (GameLibrary.IsWebUrl(url)) messenger.Send(new LinkWanted(new OpenedLink(new ListLink(null, url)))); }

    // ---- changing ----

    /// <summary>Makes a change and reads everything again, saying what was done with a way back.</summary>
    private bool Do(Func<ReferenceFiles, IReadOnlyList<FileChange>> change, string? said, Func<string>? orSaid = null)
    {
        if (Files is not { } files) return false;
        var (worked, settings) = (false, false);
        try
        {
            var done = change(files);
            said = orSaid?.Invoke() ?? said;
            settings = done.Concat(undoing).Any(c => Path.GetFileName(c.Path).Equals("game.yaml", StringComparison.OrdinalIgnoreCase));
            if (said is null) ClearNotice(); else (undo, undoRename, CanUndo, Notice) = (done, null, true, said);
            worked = true;
        }
        catch (GameChangedException) { status.Message = "That changed outside Sidecar, so nothing was done. It's been read again; try again."; }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException or ArgumentException or YamlPatchException or OperationCanceledException or Win32Exception) { status.Message = e.Message; }
        // The lists go first: what a card shows of its goal comes from there, and they tell this to read again.
        if (settings) messenger.Send(new GameSettingsChanged());   // which reads everything
        else Lists.Reload();
        if (worked) messenger.Send(new ScreenUsed());
        if (worked && said is not null) Said?.Invoke(said, true);
        return worked;
    }

    private IReadOnlyList<FileChange> undoing = [];

    private bool DoCards(Func<CardEditor, IReadOnlyList<FileChange>> change, Func<string> said) =>
        game is { } of && nowPlaying.Folder?.Folder is { } playthrough && Do(_ => change(new CardEditor(of.FolderPath, playthrough, recycleBin, DateOnly.FromDateTime(clock()))), null, said);

    // ---- what a card has to do with the rest ----

    /// <summary>Makes a goal for a card and starts it, or takes one that's there already.</summary>
    public async Task StartGoal(ReferenceItem item)
    {
        if (game is not { } of) return;
        if (nowPlaying.Playthrough.FindCard(item.Id)?.Goal is { } goal)
        {
            Lists.Start(goal.List.Definition, goal.Definition.Title);
            return;
        }
        var like = nowPlaying.Playthrough.Goals
            .FirstOrDefault(g => nowPlaying.FindCardOf(g.Definition) is null && (Names.Same(g.Definition.Title, item.Name) || item is WebPageCard page && g.Definition.Links.Any(l => l.Url == page.Url)));
        if (like?.Definition is { } there)
        {
            var choice = await questions.Choose("Start working on this", $"\"{there.Title}\" in {like.List.Definition.Name} looks like the same thing. Connect it to this card, with what it needs?", "Connect it", "Make a new goal");
            if (choice < 0 || game?.FolderPath != of.FolderPath) return;
            if (choice == 0)
            {
                DoCards(c => GameFiles.Change(of.FolderPath, () =>
                {
                    c.Connect(item, like.List.Definition, there.Title);
                    if (!like.IsFinished) c.Start(like.List.Definition.File, there.Title);
                }), () => $"{there.Title} is this card's goal now");
                return;
            }
        }
        var form = new StartForm(item.Name, LookUps.BeforeColon(item.Name), nowPlaying.Playthrough.Lists.Select(l => l.Definition).Where(l => l.Readable).ToList(), nowPlaying.Look.HasAddress);
        if (await goalDialogs.StartGoal(form) is not { } answer || game?.FolderPath != of.FolderPath) return;
        CardStart? done = null;
        var lookup = string.IsNullOrWhiteSpace(answer.Lookup) || Names.Same(answer.Lookup, answer.Title) ? null : answer.Lookup.Trim();
        DoCards(c => (done = c.Start(item, answer.Title, lookup, answer.ListFile, answer.NewList)).Changes, () => ListsViewModel.WorkingOn(done!.Title));
    }

    public async Task EditNotes(ReferenceItem item)
    {
        if (await questions.EditText("Notes", $"Notes for \"{item.Name}\":", item.Notes ?? "") is not { } notes) return;
        Do(f => f.Set(item, item with { Notes = notes }), $"Changed the notes of \"{item.Name}\"");
    }

    public void RemoveText(ReferenceItem item)
    {
        if (item is WebPageCard page) Do(f => f.Set(page, page with { Text = null }), $"Took the highlighted text off \"{page.Name}\"");
    }

    public Task Include(ReferenceItem item) => Lists.Include(item);

    public bool IsPinned(ReferenceItem item) => item.Id is not null && game?.Config.Pages.Any(p => Same(p.Card, item.Id)) == true;

    public void SwitchPin(ReferenceItem item)
    {
        if (IsPinned(item)) DoCards(c => c.Unpin(item), () => $"\"{item.Name}\" isn't in the sidebar anymore");
        else DoCards(c => c.Pin(item), () => $"\"{item.Name}\" is in the sidebar now");
    }

    /// <summary>Makes a page that's only in the sidebar a card instead.</summary>
    public void TakeFromSidebar(PageConfig page)
    {
        if (!DoCards(c => c.MoveToReference(page), () => $"\"{page.Title}\" is in Reference now")) return;
        CloseItem();
        Open();
    }

    [RelayCommand]
    private void Undo()
    {
        if (undo is not { } done) return;
        Flush();
        messenger.Send(new GameFilesChanging());
        undoing = done;
        Do(f =>
        {
            if (undoRename is { } back) back(); else f.Undo(done);
            return [];
        }, null);
        undoing = [];
        messenger.Send(new GameFilesChanged());
    }

    private void ClearNotice() => (undo, undoRename, CanUndo, Notice) = (null, null, false, null);

    /// <summary>Asks what to call it, then adds what was copied or picked. False when it was called off or didn't work.</summary>
    public async Task<bool> Add(IReadOnlyList<PasteChoice> choices, string? title = null, bool fromHere = true, string? highlighted = null)
    {
        if (game is not { } to || choices.Count == 0) return false;
        if (choices.Count == 1 && !CanKeep(choices[0])) return false;
        var page = fromHere ? FindPageHere() : null;
        var known = choices[0].Url is { } url ? all.FirstOrDefault(c => c.Item is WebPageCard page && SameAddress(page.Url, url)) : null;
        if (known is not null && !string.IsNullOrWhiteSpace(highlighted))
        {
            var where = await questions.Choose("Add to reference", $"This page is already here, as \"{known.Name}\".", "Add the text to its notes", "Add another card");
            if (where < 0 || game?.FolderPath != to.FolderPath) return false;
            if (where == 0) return Do(f => f.Set(known.Item, known.Item with { Notes = known.Item.Notes is { } notes ? $"{notes}\n\n{highlighted.Trim()}" : highlighted }), $"Added the text to the notes of \"{known.Name}\"");
        }
        var form = new ReferenceForm("Add to reference", choices, title ?? choices[0].Suggestion ?? page?.Label ?? "", GroupToOffer(), page?.Url, Groups,
            known is null ? null : $"This page is already here, as \"{known.Name}\". You can add it again.") { HasSource = choices.Any(c => c.Url is null), Highlighted = highlighted, Tags = [.. tags], AllTags = Tags };
        if (await referenceDialogs.EditReference(form) is not { } answer || game?.FolderPath != to.FolderPath) return false;

        var choice = choices[answer.Choice];
        if (!CanKeep(choice)) return false;
        var today = DateOnly.FromDateTime(clock());
        lastFile = null;
        if (!Do(f => choice.Url is { } address ? f.AddPage(answer.Title, answer.Group, address, today, answer.KeepsText ? highlighted : null, answer.Tags) : AddFile(f, answer, choice, today),
            $"Added \"{Names.Clean(answer.Title)}\"")) return false;
        lastGroup = answer.Group ?? "";
        // What was just added should be in view.
        if (Cards.Count > 0 && ReferenceEquals(Cards[0], all[0])) return true;
        (group, kind) = (null, null);
        tags.Clear();
        Filter = "";
        ShowCards();
        return true;
    }

    private IReadOnlyList<FileChange> AddFile(ReferenceFiles files, ReferenceAnswer answer, PasteChoice choice, DateOnly today)
    {
        var (file, done) = files.AddFile(answer.Title, answer.Group, choice.Extension, choice.Data, answer.Source, today, answer.Tags);
        lastFile = file;
        return done;
    }

    private static bool SameAddress(string? one, string? other) =>
        Uri.TryCreate(one, UriKind.Absolute, out var a) && Uri.TryCreate(other, UriKind.Absolute, out var b) && a.AbsoluteUri == b.AbsoluteUri;

    /// <summary>Says so when it's a picture that couldn't be shown afterwards.</summary>
    private bool CanKeep(PasteChoice choice)
    {
        if (choice.Kind != ReferenceKind.Picture) return true;
        if (ImageSize.ReadSize(choice.Data) is not { } size) status.Message = "That isn't a picture Sidecar can show.";
        else if (size.Width * size.Height > ImageSize.MostPixels) status.Message = $"That picture is too large ({size.Width} by {size.Height}).";
        else return true;
        return false;
    }

    /// <summary>The group that's in view, else the one last used: things tend to be added a few at a time.</summary>
    private string GroupToOffer() => !string.IsNullOrEmpty(group) ? group : lastGroup ?? all.FirstOrDefault(c => c.Item is not FileCard { IsListed: false })?.Item.Groups.FirstOrDefault() ?? "";

    [RelayCommand]
    private async Task AddAddress()
    {
        if (await questions.AskText("Add a web page", "Its address:", "https://") is not { } url) return;
        if (!GameLibrary.IsWebUrl(url) || new Uri(url).Host.Length == 0) { status.Message = "An address starts with http:// or https://."; return; }
        await Add([new PasteChoice(ReferenceKind.Page, "", [], url)], LinkLabel.Short(url, ""), fromHere: false);
    }

    /// <summary>Adds an empty text and opens it for typing.</summary>
    [RelayCommand]
    private async Task AddText()
    {
        var empty = new PasteChoice(ReferenceKind.Text, ".md", TextFile.Encode("", TextFormat.Default));
        if (!await Add([empty], "", fromHere: false)) return;
        if (lastFile is not { } file) return;
        OpenFile(file, null);
        if (CardFor(file) is { } card) FindPane(card.Item)?.Item.EditTextCommand.Execute(null);
    }

    [RelayCommand]
    private async Task AddFiles()
    {
        foreach (var path in await filePickers.PickReferenceFiles("Add to reference", several: true)) await AddFile(path);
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
            status.Message = $"Sidecar can't show {Path.GetFileName(path)}. Pictures, .csv, .md and .txt files work.";
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException) { status.Message = $"Couldn't read {Path.GetFileName(path)}: {e.Message}"; }
        return null;
    }

    public async Task Edit(ReferenceItem item)
    {
        if (game is not { } of) return;
        var form = new ReferenceForm("Edit", [], item.Name, string.Join(", ", item.Groups), (item as FileCard)?.Source, Groups) { CanGroup = item.Groups.Count < 2, HasSource = item is FileCard, Url = (item as WebPageCard)?.Url, Tags = item.Tags, AllTags = Tags };
        if (await referenceDialogs.EditReference(form) is not { } answer || game?.FolderPath != of.FolderPath) return;
        // Only a file has a source.
        var source = item is FileCard ? answer.Source : null;
        if (nowPlaying.Folder is null) Do(f => f.Update(item, answer.Title, answer.Group, source, answer.Url, answer.Tags), $"Changed \"{Names.Clean(answer.Title)}\"");
        else
        {
            messenger.Send(new GameFilesChanging());
            var links = Names.Clean(answer.Title) == item.Name ? null : nowPlaying.Open?.CreateNoteLinkEditor(recycleBin);
            LinkedRename? renamed = null;
            if (DoCards(c => links is null ? c.Update(item, answer.Title, answer.Group, source, answer.Url, answer.Tags)
                : (renamed = links.Rename(NoteTargets.Of(item), () =>
                {
                    c.Update(item, answer.Title, answer.Group, source, answer.Url, answer.Tags);
                    return Names.Clean(answer.Title);
                })).Done, () => $"Changed \"{Names.Clean(answer.Title)}\"") && renamed is { } known && CanUndo) undoRename = () => links!.Undo(known);
            messenger.Send(new GameFilesChanged());
        }
    }

    public void Delete(ReferenceItem item)
    {
        foreach (var view in ReferencePanes.Select(p => p.Item).Where(v => v.Item.IsSameEntry(item)).ToList()) ClosePane(view);
        if (nowPlaying.Folder is null) Do(f => f.Delete(item), $"Deleted \"{item.Name}\"");
        else DoCards(c => c.Delete(item), () => $"Deleted \"{item.Name}\"");
    }

    public void Reattach(ReferenceItem item, string file)
    {
        if (Do(f => f.Reattach(item, file), $"\"{item.Name}\" is {file} now")) OpenFile(file, null);
    }

    public async Task ReplaceWithFile(ReferenceItem item)
    {
        if (game is not { } of) return;
        var picked = await filePickers.PickReferenceFiles($"Replace \"{item.Name}\"", several: false);
        if (picked.Count > 0 && game?.FolderPath == of.FolderPath) ReplaceWithFile(item, picked[0]);
    }

    public void ReplaceWithFile(ReferenceItem item, string path) { if (ChoiceFor(path) is { } choice) Replace(item, choice); }

    /// <summary>Puts other contents in an item's place, keeping its title and group.</summary>
    public void Replace(ReferenceItem item, PasteChoice choice)
    {
        if (choice.Url is not null) { status.Message = "A web address can't take the place of a file. Add it as an item of its own."; return; }
        if (!CanKeep(choice)) return;
        Flush();
        var wasShown = FindPane(item) is not null;
        IReadOnlyList<FileChange> done = [];
        if (!Do(f => done = f.Replace(item, choice.Extension, choice.Data), $"Replaced \"{item.Name}\"")) return;
        // Of another kind, it has another file now, and its pane closed with the old one.
        if (!wasShown) return;
        if (done.FirstOrDefault(c => c.After is not null && Path.GetFileName(c.Path) != ReferenceFiles.IndexName) is not { } file) return;
        var name = Path.GetFileName(file.Path);
        if (CardFor(name) is { } card && FindPane(card.Item) is not null) return;
        OpenFile(name, null);
    }

    internal bool Save(string file, byte[] before, byte[] after) => Do(f => f.Save(file, before, after), $"Changed \"{CardFor(file)?.Name ?? file}\"");

    // ---- tags ----

    internal IReadOnlyList<TagChoiceViewModel> TagChoicesFor(ReferenceItem item) =>
    [
        .. Tags.Select(tag => new TagChoiceViewModel(tag, item.Tags.Any(t => Names.Same(t, tag)), () => { SwitchTag(item, tag); return Task.CompletedTask; })),
        new TagChoiceViewModel("New tag...", false, () => NewTag(item)),
    ];

    private void SwitchTag(ReferenceItem item, string tag)
    {
        var had = item.Tags.Any(t => Names.Same(t, tag));
        Do(f => f.Set(item, item with { Tags = had ? item.Tags.Where(t => !Names.Same(t, tag)).ToList() : [.. item.Tags, tag] }), had ? $"Took the tag {tag} off \"{item.Name}\"" : $"Tagged \"{item.Name}\" {tag}");
    }

    private async Task NewTag(ReferenceItem item)
    {
        if (game is not { } of || await questions.AskText("New tag", $"A tag for \"{item.Name}\":") is not { } typed || game?.FolderPath != of.FolderPath) return;
        if (Names.Clean(typed) is { Length: > 0 } tag && !item.Tags.Any(t => Names.Same(t, tag))) SwitchTag(item, Tags.FirstOrDefault(t => Names.Same(t, tag)) ?? tag);
    }

    [RelayCommand]
    private async Task RenameTag()
    {
        if (tags is not [var from]) return;
        if (await questions.AskText("Rename tag", "New name:", from) is not { } to || to == from) return;
        if (!Do(f => f.RenameTag(from, to), $"Renamed {from} to {Names.Clean(to)}")) return;
        tags.Clear();
        PickTag(Names.Clean(to));
    }

    [RelayCommand]
    private async Task RenameGroup()
    {
        if (string.IsNullOrEmpty(group)) return;
        var from = group;
        if (await questions.AskText("Rename group", "New name:", from) is not { } to || to == from) return;
        if (Do(f => f.RenameGroup(from, to), $"Renamed {from} to {Names.Clean(to)}")) Pick(Names.Clean(to), kind);
    }
}
