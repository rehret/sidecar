using System.Globalization;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Media;
using Avalonia.Media.Imaging;
using Sidecar.App.Services.Pictures;
using Sidecar.Core.Config;

namespace Sidecar.App.Controls;

/// <summary>A game's icon, or its first letter on a color of its own.</summary>
public sealed class GameIcon : Control
{
    private static readonly Color[] Colors = [.. new[] { "#5B67D8", "#2F855A", "#B7791F", "#C05621", "#B83280", "#2B6CB0", "#6B46C1", "#2C7A7B" }.Select(Color.Parse)];

    public static readonly StyledProperty<GameEntry?> GameProperty = AvaloniaProperty.Register<GameIcon, GameEntry?>(nameof(Game));

    private Bitmap? image;
    private (string Path, DateTime Changed)? shown;

    public GameEntry? Game { get => GetValue(GameProperty); set => SetValue(GameProperty, value); }

    protected override void OnPropertyChanged(AvaloniaPropertyChangedEventArgs change)
    {
        base.OnPropertyChanged(change);
        if (change.Property == GameProperty && VisualRoot is not null) Load();
    }

    protected override void OnAttachedToVisualTree(VisualTreeAttachmentEventArgs e)
    {
        base.OnAttachedToVisualTree(e);
        GameIcons.Changed += OnIconChanged;
        Load();
    }

    protected override void OnDetachedFromVisualTree(VisualTreeAttachmentEventArgs e)
    {
        base.OnDetachedFromVisualTree(e);
        GameIcons.Changed -= OnIconChanged;
        shown = null;
        Show(null);
    }

    private void OnIconChanged(string folder)
    {
        if (string.Equals(folder, Game?.FolderPath, StringComparison.OrdinalIgnoreCase)) Load();
    }

    private void Load()
    {
        (string, DateTime)? wanted = Game is { } game && GamePicture.Find(game.FolderPath, GamePicture.Icon) is { } path ? (path, File.GetLastWriteTimeUtc(path)) : null;
        if (wanted is not null && wanted == shown) return;
        shown = wanted;
        Show(wanted is { } file ? Read(file.Item1) : null);
        if (image is null) shown = null;   // half copied, perhaps: tried again next time
    }

    private void Show(Bitmap? value)
    {
        var old = image;
        image = value;
        old?.Dispose();
        InvalidateVisual();
    }

    private static Bitmap? Read(string path)
    {
        try
        {
            var data = File.ReadAllBytes(path);
            if (ImageSize.ReadSize(data) is not { } size || size.Width * size.Height > ImageSize.MostPixels) return null;
            using var stream = new MemoryStream(data);
            return size.Width > 64 ? Bitmap.DecodeToWidth(stream, 64, BitmapInterpolationMode.HighQuality) : new Bitmap(stream);
        }
        catch (Exception) { return null; }   // whatever is wrong with it, the letter will do
    }

    public override void Render(DrawingContext context)
    {
        if (Game is not { } game) return;
        var area = new Rect(Bounds.Size);
        using var rounded = context.PushClip(new RoundedRect(area, area.Width / 5));
        if (image is { } icon)
        {
            var fit = icon.Size.AspectRatio >= 1 ? new Size(area.Width, area.Width / icon.Size.AspectRatio) : new Size(area.Height * icon.Size.AspectRatio, area.Height);
            using var smooth = context.PushRenderOptions(new RenderOptions { BitmapInterpolationMode = BitmapInterpolationMode.HighQuality });
            context.DrawImage(icon, area.CenterRect(new Rect(fit)));
            return;
        }
        var name = game.DisplayName;
        context.FillRectangle(new SolidColorBrush(Colors[(int)(name.Aggregate(0u, (sum, c) => sum * 31 + char.ToLowerInvariant(c)) % Colors.Length)]), area);
        var letter = new FormattedText(StringInfo.GetNextTextElement(name).ToUpper(CultureInfo.CurrentCulture), CultureInfo.CurrentCulture, FlowDirection.LeftToRight,
            new Typeface(FontFamily.Default, weight: FontWeight.SemiBold), area.Height * 0.6, Brushes.White);
        context.DrawText(letter, new Point((area.Width - letter.Width) / 2, (area.Height - letter.Height) / 2));
    }
}
