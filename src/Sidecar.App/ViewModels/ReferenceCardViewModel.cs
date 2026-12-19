using Avalonia.Media.Imaging;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using Sidecar.App.Controls;
using Sidecar.App.Services;
using Sidecar.Core.Lists;
using Sidecar.Core.Reference;
using Sidecar.Core.Search;

namespace Sidecar.App.ViewModels;

/// <summary>One item in the collection.</summary>
public sealed partial class ReferenceCardViewModel(ReferenceViewModel owner, ReferenceItem item) : ObservableObject
{
    private const int PreviewRows = 5, PreviewCells = 3, PreviewText = 400;

    public ReferenceItem Item { get; private set; } = item;
    public FilePreview? Preview { get; private set; }

    public string Name => Item.Name;
    public string Detail => string.Join(" · ", [KindText, .. Item.Groups]);
    private string KindText => Item.IsMissing ? "Its file is missing" : Item.Kind switch
    {
        ReferenceKind.Picture => "Picture",
        ReferenceKind.Page => "Web page",
        ReferenceKind.Table => Preview?.Table is { } t ? $"Table, {t.Rows.Count} {(t.Rows.Count == 1 ? "row" : "rows")}" : "Table",
        ReferenceKind.Text => "Text",
        _ => Path.GetExtension(Item.File)!.TrimStart('.').ToUpperInvariant() + " file",
    };

    public Bitmap? Picture => Preview?.Picture;
    public IReadOnlyList<IReadOnlyList<string>> Rows => Preview?.Table is { } t ? t.Rows.Take(PreviewRows).Select(r => (IReadOnlyList<string>)r.Take(PreviewCells).ToList()).ToList() : [];
    public string? Text => Preview?.Text is { } text ? Plain(text, Item.IsMarkdown) : null;
    /// <summary>Instead of a preview, when there's nothing to preview.</summary>
    public string? Instead => Item.IsMissing ? $"{Item.File} isn't in the reference folder anymore. Open this to pick the file it is now, or to remove it."
        : Preview is { Picture: null, Table: null, Text: null } ? "No preview" : null;
    public bool IsPage => Item.Kind == ReferenceKind.Page;
    public string? Site => IsPage ? LinkLabel.Short(Item.Url!, "") : null;
    public string? Address => IsPage ? Item.Url : null;

    public void Show(FilePreview? preview)
    {
        if (ReferenceEquals(preview, Preview)) return;
        Preview = preview;
        OnPropertyChanged(string.Empty);
    }

    public void Update(ReferenceItem item)
    {
        if (item.Equals(Item)) return;
        Item = item;
        OnPropertyChanged(string.Empty);
    }

    /// <summary>Whether its title, group, address or contents hold every typed word.</summary>
    public bool Matches(IReadOnlyList<string> words) => words.All(w => In(w, Name) || Item.Groups.Any(g => In(w, g)) || In(w, Item.Url) || In(w, Preview?.Text)
        || Preview?.Table is { } t && (t.Headings.Any(c => In(w, c)) || t.Rows.Any(r => r.Any(c => In(w, c)))));

    private static bool In(string word, string? text) => text is not null && SearchIndex.PlaceOf(word, text) >= 0;

    /// <summary>The start of a text, without empty lines.</summary>
    private static string Plain(string text, bool isMarkdown)
    {
        var start = text[..Math.Min(text.Length, PreviewText)];
        return string.Join("\n", (isMarkdown ? ReadingView.PlainText(start) : start).Split('\n').Select(l => l.Trim()).Where(l => l.Length > 0));
    }

    [RelayCommand] private void Open() => owner.OpenItem(Item);
    [RelayCommand] private Task Edit() => owner.Edit(Item);
    [RelayCommand] private void Delete() => owner.Delete(Item);
}
