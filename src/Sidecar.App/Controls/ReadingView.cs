using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.Documents;
using Avalonia.Input;
using Avalonia.Layout;
using Avalonia.Media;
using Avalonia.Threading;
using Markdig;
using Markdig.Extensions.Tables;
using Markdig.Extensions.TaskLists;
using Markdig.Syntax;
using Markdig.Syntax.Inlines;
using Inline = Markdig.Syntax.Inlines.Inline;

namespace Sidecar.App.Controls;

/// <summary>Text to read: Markdown with its headings, lists and tables drawn, or plain text as it is.</summary>
public sealed class ReadingView : StackPanel
{
    private static readonly MarkdownPipeline Pipeline = new MarkdownPipelineBuilder().UsePipeTables().UseEmphasisExtras().UseTaskLists().UseAutoLinks().Build();

    public static readonly StyledProperty<string?> TextProperty = AvaloniaProperty.Register<ReadingView, string?>(nameof(Text));
    public static readonly StyledProperty<bool> IsMarkdownProperty = AvaloniaProperty.Register<ReadingView, bool>(nameof(IsMarkdown));
    public static readonly StyledProperty<int?> LineProperty = AvaloniaProperty.Register<ReadingView, int?>(nameof(Line));

    public string? Text { get => GetValue(TextProperty); set => SetValue(TextProperty, value); }
    public bool IsMarkdown { get => GetValue(IsMarkdownProperty); set => SetValue(IsMarkdownProperty, value); }
    /// <summary>A line of the text to bring into view and mark, counted from 0.</summary>
    public int? Line { get => GetValue(LineProperty); set => SetValue(LineProperty, value); }

    /// <summary>A link was clicked.</summary>
    public event Action<string>? LinkOpened;

    /// <summary>The words alone, for a small preview.</summary>
    public static string PlainText(string markdown)
    {
        try { return Markdown.ToPlainText(markdown, Pipeline); }
        catch (ArgumentException) { return markdown; }   // nested deeper than the parser goes
    }

    private readonly List<(int Line, TextBlock Block)> lines = [];

    public ReadingView() => Spacing = 12;

    protected override void OnPropertyChanged(AvaloniaPropertyChangedEventArgs change)
    {
        base.OnPropertyChanged(change);
        if (change.Property == TextProperty || change.Property == IsMarkdownProperty) Draw();
        if (change.Property == LineProperty) ShowLine();
    }

    private void Draw()
    {
        Children.Clear();
        lines.Clear();
        if (Text is { Length: > 0 } text)
        {
            MarkdownDocument? parsed = null;
            try { if (IsMarkdown) parsed = Markdown.Parse(text, Pipeline); }
            catch (ArgumentException) { }   // nested deeper than the parser goes
            if (parsed is null) DrawPlain(text);
            else foreach (var block in parsed) Children.Add(Draw(block));
        }
        ShowLine();
    }

    /// <summary>Paragraphs of their own, so a line that was searched for can be found back.</summary>
    private void DrawPlain(string text)
    {
        var all = text.Replace("\r\n", "\n").Split('\n');
        for (int start = 0, end; start < all.Length; start = end + 1)
        {
            for (end = start; end < all.Length && all[end].Trim().Length > 0;) end++;
            if (end > start) Children.Add(Block(start, new Run(string.Join("\n", all[start..end]))));
        }
    }

    private void ShowLine()
    {
        foreach (var (_, block) in lines) block.Background = null;
        if (Line is not { } wanted || lines.LastOrDefault(l => l.Line <= wanted).Block is not { } target) return;
        target[!TextBlock.BackgroundProperty] = this.GetResourceObservable("FoundBrush").ToBinding();
        Dispatcher.UIThread.Post(() => target.BringIntoView(new Rect(0, -120, target.Bounds.Width, target.Bounds.Height + 240)), DispatcherPriority.Loaded);   // with some of what's around it
    }

    private SelectableTextBlock Block(int line, params Avalonia.Controls.Documents.Inline[] content)
    {
        var block = new SelectableTextBlock { TextWrapping = TextWrapping.Wrap, FontSize = 14, LineHeight = 22, Inlines = [.. content] };
        lines.Add((line, block));
        Follow(block);
        return block;
    }

    private SelectableTextBlock Block(LeafBlock leaf) => Block(leaf.Line, leaf.Inline is { } inline ? [.. Draw(inline)] : [new Run(leaf.Lines.ToString())]);

    private Control Draw(Block block)
    {
        switch (block)
        {
            case HeadingBlock heading:
                var title = Block(heading);
                (title.FontSize, title.LineHeight) = heading.Level switch { 1 => (24, 32), 2 => (19, 27), 3 => (16, 24), _ => (14, 22) };
                title.FontWeight = FontWeight.SemiBold;
                title.Margin = new Thickness(0, Children.Count > 0 ? 8 : 0, 0, -4);
                return title;
            case ListBlock list:
                return Draw(list);
            case QuoteBlock quote:
                return Boxed(Stack(quote), new Thickness(3, 0, 0, 0), new Thickness(14, 2, 0, 2), null);
            case Table table:
                return Draw(table);
            case CodeBlock code:
                var text = Block(code);
                text.FontFamily = new FontFamily("Cascadia Mono, Consolas, monospace");
                text.FontSize = 13;
                return Boxed(text, default, new Thickness(14, 10), "RaisedBrush");
            case ThematicBreakBlock:
                return Boxed(new Panel(), new Thickness(0, 1, 0, 0), default, null);
            case LeafBlock leaf:
                return Block(leaf);
            case ContainerBlock container:
                return Stack(container);
            default:
                return new Panel();
        }
    }

    private StackPanel Stack(ContainerBlock container)
    {
        var stack = new StackPanel { Spacing = container is ListItemBlock ? 4 : 10 };
        foreach (var child in container) stack.Children.Add(Draw(child));
        return stack;
    }

    private static Border Boxed(Control content, Thickness border, Thickness padding, string? background)
    {
        var box = new Border { Child = content, BorderThickness = border, Padding = padding, CornerRadius = new CornerRadius(background is null ? 0 : 6) };
        box[!Border.BorderBrushProperty] = box.GetResourceObservable("StrongLineBrush").ToBinding();
        if (background is not null) box[!Border.BackgroundProperty] = box.GetResourceObservable(background).ToBinding();
        return box;
    }

    private Grid Draw(ListBlock list)
    {
        var grid = new Grid { ColumnDefinitions = new ColumnDefinitions("Auto,*"), RowSpacing = list.IsLoose ? 10 : 4 };
        var number = int.TryParse(list.OrderedStart, out var first) ? first : 1;
        foreach (var item in list)
        {
            var row = grid.RowDefinitions.Count;
            grid.RowDefinitions.Add(new RowDefinition(GridLength.Auto));
            // A task's own box takes the place of the bullet.
            var isTask = item is ListItemBlock { Count: > 0 } entry && entry[0] is ParagraphBlock { Inline.FirstChild: TaskList };
            var mark = new TextBlock { Text = isTask ? "" : list.IsOrdered ? $"{number++}." : "•", FontSize = 14, LineHeight = 22, MinWidth = isTask ? 4 : 22, Margin = new Thickness(4, 0, 4, 0) };
            mark[!TextBlock.ForegroundProperty] = mark.GetResourceObservable("MutedBrush").ToBinding();
            var content = Draw(item);
            Grid.SetRow(mark, row);
            Grid.SetRow(content, row);
            Grid.SetColumn(content, 1);
            grid.Children.Add(mark);
            grid.Children.Add(content);
        }
        return grid;
    }

    private Control Draw(Table table)
    {
        var rows = table.OfType<TableRow>().ToList();
        var columns = rows.Max(r => r.Count);
        var grid = new Grid { HorizontalAlignment = HorizontalAlignment.Left };
        for (var c = 0; c < columns; c++) grid.ColumnDefinitions.Add(new ColumnDefinition(GridLength.Auto) { MaxWidth = 420 });
        foreach (var (row, r) in rows.Select((row, r) => (row, r)))
        {
            grid.RowDefinitions.Add(new RowDefinition(GridLength.Auto));
            for (var c = 0; c < columns; c++)
            {
                var text = c < row.Count && row[c] is TableCell { Count: > 0 } cell && cell[0] is LeafBlock leaf ? Block(leaf) : Block(row.Line);
                if (row.IsHeader) text.FontWeight = FontWeight.SemiBold;
                if (c < table.ColumnDefinitions.Count && table.ColumnDefinitions[c].Alignment is TableColumnAlign.Right) text.TextAlignment = TextAlignment.Right;
                var box = Boxed(text, new Thickness(0, 0, c == columns - 1 ? 0 : 1, r == rows.Count - 1 ? 0 : 1), new Thickness(12, 7), null);
                Grid.SetRow(box, r);
                Grid.SetColumn(box, c);
                grid.Children.Add(box);
            }
        }
        var outline = Boxed(grid, new Thickness(1), default, "PanelBrush");
        outline.HorizontalAlignment = HorizontalAlignment.Left;
        return new ScrollViewer { Content = outline, HorizontalScrollBarVisibility = Avalonia.Controls.Primitives.ScrollBarVisibility.Auto, VerticalScrollBarVisibility = Avalonia.Controls.Primitives.ScrollBarVisibility.Disabled };
    }

    private IEnumerable<Avalonia.Controls.Documents.Inline> Draw(ContainerInline container) => container.SelectMany(Draw);

    private IEnumerable<Avalonia.Controls.Documents.Inline> Draw(Inline inline)
    {
        switch (inline)
        {
            case LiteralInline literal: return [new Run(literal.Content.ToString())];
            // Pasted text means its line breaks, and the notes show them too.
            case LineBreakInline: return [new Run("\n")];
            case CodeInline code:
                var run = new Run(code.Content) { FontFamily = new FontFamily("Cascadia Mono, Consolas, monospace"), FontSize = 13 };
                run[!TextElement.BackgroundProperty] = this.GetResourceObservable("RaisedBrush").ToBinding();
                return [run];
            case EmphasisInline emphasis:
                var span = new Span { Inlines = [.. Draw((ContainerInline)emphasis)] };
                if (emphasis.DelimiterChar == '~') span.TextDecorations = TextDecorations.Strikethrough;
                else if (emphasis.DelimiterCount > 1) span.FontWeight = FontWeight.SemiBold;
                else span.FontStyle = FontStyle.Italic;
                return [span];
            case TaskList task: return [new Run(task.Checked ? "☑ " : "☐ ")];
            case LinkInline { Url: { } url } link: return [Link(string.Concat(link.Descendants<LiteralInline>().Select(l => l.Content.ToString())), url)];
            case AutolinkInline auto: return [Link(auto.Url, auto.Url)];
            case HtmlInline html: return [new Run(html.Tag)];
            case HtmlEntityInline entity: return [new Run(entity.Transcoded.ToString())];
            case ContainerInline container: return Draw(container);
            default: return [];
        }
    }

    private readonly List<(Run Text, string Url)> links = [];

    private Run Link(string text, string url)
    {
        var run = new Run(text.Length > 0 ? text : url) { TextDecorations = TextDecorations.Underline };
        run[!TextElement.ForegroundProperty] = this.GetResourceObservable("AccentBrush").ToBinding();
        links.Add((run, url));
        return run;
    }

    /// <summary>Makes a block's links work. They're ordinary text, so they wrap and can be selected like the rest.</summary>
    private void Follow(SelectableTextBlock block)
    {
        if (links.Count == 0) return;
        var at = 0;
        var places = new List<(int Start, int End, string Url)>();
        Walk(block.Inlines!);
        links.Clear();

        string? Under(Point point)
        {
            var hit = block.TextLayout.HitTestPoint(point);
            return hit.IsInside ? places.FirstOrDefault(p => hit.TextPosition >= p.Start && hit.TextPosition < p.End).Url : null;
        }
        var hand = new Cursor(StandardCursorType.Hand);
        var text = block.Cursor;
        block.PointerMoved += (_, e) => block.Cursor = Under(e.GetPosition(block)) is null ? text : hand;
        block.AddHandler(PointerReleasedEvent, (_, e) =>
        {
            if (e.InitialPressMouseButton == MouseButton.Left && string.IsNullOrEmpty(block.SelectedText) && Under(e.GetPosition(block)) is { } url) LinkOpened?.Invoke(url);
        }, Avalonia.Interactivity.RoutingStrategies.Bubble, handledEventsToo: true);

        void Walk(InlineCollection inlines)
        {
            foreach (var inline in inlines)
            {
                if (inline is Span span) { Walk(span.Inlines); continue; }
                if (inline is not Run { Text: { } words } run) continue;
                if (links.FirstOrDefault(l => ReferenceEquals(l.Text, run)).Url is { } url) places.Add((at, at + words.Length, url));
                at += words.Length;
            }
        }
    }
}
