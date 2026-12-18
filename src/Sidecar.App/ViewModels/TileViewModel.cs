using Avalonia.Media;
using CommunityToolkit.Mvvm.Input;

namespace Sidecar.App.ViewModels;

/// <summary>A tile on home that opens or starts something.</summary>
public sealed partial class TileViewModel(TileKind kind, string title, string detail, object target, Action open, string? site = null)
{
    /// <summary>Everything that makes this tile differ from another.</summary>
    public object Shows => (kind, title, detail, target);

    private static readonly IBrush[] Colors = new[] { "#3F7D6E", "#8A5A3C", "#4C6A9B", "#6A5C99", "#8C4A5E", "#5E7340" }.Select(Brush.Parse).ToArray();

    public string Title => title;
    public string Detail => detail;
    public bool IsPage => kind == TileKind.Page;
    public bool IsNote => kind == TileKind.Note;
    public bool IsApps => kind == TileKind.Apps;
    public string Letter => title.FirstOrDefault(char.IsLetterOrDigit) is var c and not '\0' ? char.ToUpperInvariant(c).ToString() : "";

    /// <summary>A site keeps its color: string hash codes differ from run to run, so add up the letters.</summary>
    public IBrush Color => Colors[kind switch { TileKind.Note => 3, TileKind.Apps => 4, _ => (site ?? title).Sum(c => c) % Colors.Length }];

    [RelayCommand] private void Open() => open();
}
