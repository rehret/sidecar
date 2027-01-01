using Avalonia.Media.Imaging;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using Sidecar.App.Controls;
using Sidecar.App.Services.Pictures;
using Sidecar.App.ViewModels.Lists;
using Sidecar.Core.Lists.Goals;
using Sidecar.Core.Lists.Lookups;
using Sidecar.Core.Reference;
using Sidecar.Core.Search;

namespace Sidecar.App.ViewModels.Reference;

/// <summary>One item in the collection.</summary>
public sealed partial class ReferenceCardViewModel(ReferenceViewModel owner, ReferenceItem item) : ObservableObject
{
    private const int PreviewRows = 5, PreviewCells = 3, PreviewText = 400;

    public ReferenceItem Item { get; private set; } = item;
    public FilePreview? Preview { get; private set; }

    public string Name => Item.Name;
    /// <summary>With a goal, how far along it is; else what it is and its groups.</summary>
    public string Detail => Standing ?? string.Join(" · ", [KindText, .. Item.Groups, .. Item.Tags]);

    // ---- its goal ----

    public string? Standing { get; private set; }
    public double Share { get; private set; }
    public bool IsFinished { get; private set; }
    public bool ShowsShare => Share > 0;
    public bool CanStart { get; private set; } = true;
    public bool IsPinned => owner.IsPinned(Item);
    public string PinText => IsPinned ? "Take out of the sidebar" : "Pin to the sidebar";

    public bool HasGoal { get; private set; }
    public bool HasSource => Item is FileCard { Source: not null };
    public bool CanOpenFile => owner.CanOpenFile(Item);
    public string EditText => IsPage ? "Title, group, tags and address..." : "Title, group, tags and source...";
    public string NotesText => Item.Notes is null ? "Add notes..." : "Edit notes...";

    private void ReadGoal()
    {
        (Standing, Share, IsFinished, CanStart, HasGoal) = (null, 0, false, true, false);
        var lists = owner.Lists;
        if (Item.Id is not { } id) return;
        if (lists.Playthrough.FindCard(id) is not { } card) return;
        var included = card.Goal is { } connected ? IncludedViewModel.For(lists, connected) : IncludedViewModel.For(lists, card);
        var inside = included.Select(row => row.Name).ToList();
        var includes = inside.Count == 0 ? null : "Includes " + (inside.Count <= 2 ? string.Join(" and ", inside) : $"{inside[0]} and {inside.Count - 1} more");
        if (card.Goal is not { } goal)
        {
            Standing = includes;
            return;
        }
        HasGoal = true;
        var place = goal.Place;
        var needs = goal.GetTotals();
        var wanted = goal.Requirements.Count(n => n.Optional && !goal.IsMet(n));
        IsFinished = place == GoalPlace.Finished;
        CanStart = place == GoalPlace.Later;
        Share = IsFinished ? 1 : goal.GetCompletion() ?? 0;
        string?[] parts = IsFinished ? ["Finished", wanted > 0 ? $"still wants {wanted}" : null]
            : [place == GoalPlace.Later ? "Later" : includes is null ? "Working on it" : null, includes, needs.Count > 0 ? $"{needs.Count(n => n.Met)} of {needs.Count}" : null];
        Standing = string.Join(" · ", parts.Where(t => t is not null));
    }
    private string KindText => Item is FileCard { IsMissing: true } ? "Its file is missing" : Item.Kind switch
    {
        ReferenceKind.Picture => "Picture",
        ReferenceKind.Page => "Web page",
        ReferenceKind.Table => Preview?.Table is { } t ? $"Table, {t.Rows.Count} {(t.Rows.Count == 1 ? "row" : "rows")}" : "Table",
        ReferenceKind.Text => "Text",
        _ => Path.GetExtension(Item.Location).TrimStart('.').ToUpperInvariant() + " file",
    };

    public Bitmap? Picture => Preview?.Picture;
    public IReadOnlyList<IReadOnlyList<string>> Rows => Preview?.Table is { } t ? t.Rows.Take(PreviewRows).Select(r => (IReadOnlyList<string>)r.Take(PreviewCells).ToList()).ToList() : [];
    /// <summary>What was highlighted on the page, or the start of a text.</summary>
    public string? Text => (Item as WebPageCard)?.Text ?? (Preview?.Text is { } text ? Plain(text, Item is FileCard { IsMarkdown: true }) : null);
    /// <summary>Instead of a preview, when there's nothing to preview.</summary>
    public string? Instead => Item is FileCard { IsMissing: true } missing ? $"{missing.File} isn't in the reference folder anymore. Open this to pick the file it is now, or to remove it."
        : !IsPage && Preview is { Picture: null, Table: null, Text: null } ? "No preview" : null;
    public bool IsPage => Item.Kind == ReferenceKind.Page;
    /// <summary>Highlighted text goes below a picture, not over it.</summary>
    public bool ShowsText => Text is not null && Picture is null;
    public bool ShowsQuote => Text is not null && Picture is not null;
    public bool ShowsAddress => IsPage && Picture is null && Text is null;
    public string? Site => Item is WebPageCard page ? LinkLabel.Short(page.Url, "") : null;
    public string? Address => (Item as WebPageCard)?.Url;

    public void Show(FilePreview? preview)
    {
        if (ReferenceEquals(preview, Preview)) return;
        Preview = preview;
        OnPropertyChanged(string.Empty);
    }

    public void Update(ReferenceItem item)
    {
        Item = item;
        ReadGoal();
        OnPropertyChanged(string.Empty);
    }

    /// <summary>Every tag there is, to switch on or off for this card.</summary>
    public IReadOnlyList<TagChoiceViewModel> TagChoices => owner.TagChoicesFor(Item);

    /// <summary>Whether its title, group, tags, address or contents hold every typed word.</summary>
    public bool Matches(IReadOnlyList<string> words) => words.All(w => In(w, Name) || Item.Groups.Concat(Item.Tags).Any(g => In(w, g)) || In(w, (Item as WebPageCard)?.Url) || In(w, Item.Notes) || In(w, (Item as WebPageCard)?.Text) || In(w, Preview?.Text)
        || Preview?.Table is { } t && (t.Headings.Any(c => In(w, c)) || t.Rows.Any(r => r.Any(c => In(w, c)))));

    private static bool In(string word, string? text) => text is not null && SearchIndex.PlaceOf(word, text) >= 0;

    /// <summary>The start of a text, without empty lines.</summary>
    private static string Plain(string text, bool isMarkdown)
    {
        var start = text[..Math.Min(text.Length, PreviewText)];
        return string.Join("\n", (isMarkdown ? ReadingView.PlainText(start) : start).Split('\n').Select(l => l.Trim()).Where(l => l.Length > 0));
    }

    [RelayCommand] private void Open() => owner.Choose(Item);
    [RelayCommand] private void AddToView() => owner.AddToView(Item);
    [RelayCommand] private void OpenAlone() => owner.OpenAlone(Item);

    /// <summary>Something is open, so the card can be added to it or opened instead of it.</summary>
    public bool ShowsViewChoices => owner.HasPanes;
    public void NoticePanes() => OnPropertyChanged(nameof(ShowsViewChoices));
    [RelayCommand] private void OpenOwnPage() => owner.OpenOwnPage(Item);
    [RelayCommand] private void OpenWebPage() => owner.OpenWebPage(Item);
    [RelayCommand] private void OpenInBrowser() => owner.OpenInBrowser(Item);
    [RelayCommand] private void CopyLink() => owner.CopyLink(Item);
    [RelayCommand] private void OpenFile() => owner.OpenFile(Item);
    [RelayCommand] private Task EditNotes() => owner.EditNotes(Item);
    [RelayCommand] private void ShowInList() => owner.ShowInList(Item);
    [RelayCommand] private void OpenSource() => owner.OpenSource(Item);
    [RelayCommand] private Task Start() => owner.StartGoal(Item);
    [RelayCommand] private Task Include() => owner.Include(Item);
    [RelayCommand] private Task ChoosePicture() => owner.ChoosePicture(Item);
    [RelayCommand] private void TakePictureAgain() => owner.TakePictureAgain(Item);
    [RelayCommand] private void RemovePicture() => owner.RemovePicture(Item);
    [RelayCommand] private void SwitchPin() => owner.SwitchPin(Item);
    [RelayCommand] private Task Edit() => owner.Edit(Item);
    [RelayCommand] private void Delete() => owner.Delete(Item);
}
