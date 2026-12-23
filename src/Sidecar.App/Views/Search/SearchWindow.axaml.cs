using Avalonia;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Interactivity;
using Avalonia.VisualTree;
using Sidecar.App.ViewModels.Search;

namespace Sidecar.App.Views.Search;

/// <summary>The search over everything. A window of its own: web pages are drawn above anything in the main one.</summary>
public partial class SearchWindow : Window
{
    private bool closing;

    public SearchWindow()
    {
        InitializeComponent();
        AddHandler(KeyDownEvent, OnKey, RoutingStrategies.Tunnel);   // before the text box takes the arrows
        Opened += (_, _) => QueryBox.Focus();
        Deactivated += (_, _) => Leave();
    }

    private SearchViewModel? Search => DataContext as SearchViewModel;

    /// <summary>Opens near the top of a window, where the eye already is.</summary>
    public void ShowOver(Window owner)
    {
        WindowStartupLocation = WindowStartupLocation.Manual;
        var left = Math.Max(0, (owner.ClientSize.Width - Width) / 2);
        Position = owner.PointToScreen(new Point(left, Math.Min(110, owner.ClientSize.Height / 8)));
        Show(owner);
        Activate();
    }

    private void Leave()
    {
        if (closing) return;
        closing = true;
        Close();
    }

    private void OnKey(object? sender, KeyEventArgs e)
    {
        switch (e.Key)
        {
            case Key.Down: Move(1); break;
            case Key.Up: Move(-1); break;
            case Key.PageDown: Move(8); break;
            case Key.PageUp: Move(-8); break;
            case Key.Enter: OpenHighlighted(); break;
            case Key.Escape: Leave(); break;
            default: return;
        }
        e.Handled = true;
    }

    private void Move(int by)
    {
        Search?.MoveHighlight(by);
        if (Search?.Highlighted is { } row) Found.ScrollIntoView(row);
    }

    // A tap on the list's empty space or scroll bar isn't a pick.
    private void OnTapped(object? sender, TappedEventArgs e)
    {
        if ((e.Source as Visual)?.FindAncestorOfType<ListBoxItem>(includeSelf: true) is not null) OpenHighlighted();
    }

    private void OpenHighlighted()
    {
        if (Search is not { Highlighted: not null } search) return;
        Leave();   // first, so what opens gets the keyboard
        search.Open();
    }
}
