using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.Documents;
using Avalonia.Media;
using Sidecar.Core.Search;

namespace Sidecar.App.Controls;

/// <summary>A line of text with the searched words marked in it.</summary>
public sealed class MatchText : TextBlock
{
    public static readonly StyledProperty<string?> LineProperty = AvaloniaProperty.Register<MatchText, string?>(nameof(Line));
    public static readonly StyledProperty<string?> QueryProperty = AvaloniaProperty.Register<MatchText, string?>(nameof(Query));

    public string? Line { get => GetValue(LineProperty); set => SetValue(LineProperty, value); }
    public string? Query { get => GetValue(QueryProperty); set => SetValue(QueryProperty, value); }

    protected override Type StyleKeyOverride => typeof(TextBlock);

    protected override void OnPropertyChanged(AvaloniaPropertyChangedEventArgs change)
    {
        base.OnPropertyChanged(change);
        if (change.Property == LineProperty || change.Property == QueryProperty) Mark();
    }

    private void Mark()
    {
        var text = Line ?? "";
        var marked = new bool[text.Length];
        foreach (var word in SearchIndex.WordsIn(Query ?? ""))
            for (var at = SearchIndex.PlaceOf(word, text); at >= 0; at = at + 1 < text.Length ? SearchIndex.PlaceOf(word, text, at + 1) : -1)
                for (var i = at; i < Math.Min(text.Length, at + word.Length); i++) marked[i] = true;
        var runs = new InlineCollection();
        for (int start = 0, end; start < text.Length; start = end)
        {
            for (end = start; end < text.Length && marked[end] == marked[start];) end++;
            var run = new Run(text[start..end]);
            if (marked[start])
            {
                run[!TextElement.BackgroundProperty] = this.GetResourceObservable("FoundBrush").ToBinding();
                run[!TextElement.ForegroundProperty] = this.GetResourceObservable("FoundTextBrush").ToBinding();
            }
            runs.Add(run);
        }
        Inlines = runs;
    }
}
