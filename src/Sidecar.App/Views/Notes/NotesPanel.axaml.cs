using Avalonia;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Interactivity;
using Avalonia.VisualTree;
using Sidecar.App.Controls;
using Sidecar.App.ViewModels.Notes;

namespace Sidecar.App.Views.Notes;

/// <summary>The open note in the notes editor. Links to web pages open in the default browser.</summary>
public partial class NotesPanel : UserControl
{
    private readonly MarkdownEditor editor = new();
    private NotesViewModel? viewModel;

    public NotesPanel()
    {
        InitializeComponent();
        editor.Changed += (text, id) => viewModel?.OnEditorChanged(text, id);
        editor.LinkFollowed += (text, line) => viewModel?.OnLink(text, line);
        editor.AddressOpened += url => _ = TopLevel.GetTopLevel(this)?.Launcher.LaunchUriAsync(url);
        editor.Emptied += () => viewModel?.ResendToEditor();
        editor.PicturePasted += (data, id) => { if (viewModel?.PastePicture(data, id) is { } markdown) editor.Insert(markdown, id); };
        // Before the text box and the list get the key: both swallow some of these.
        PickerContent.AddHandler(KeyDownEvent, OnPickerKeyDown, RoutingStrategies.Tunnel);
        this.FindControl<Panel>("EditorHost")!.Children.Add(editor);
    }

    /// <summary>Space to leave at the right end of the header, where the window's own buttons are.</summary>
    public double HeaderRoom { set => Header.Padding = new Thickness(6, 0, value, 0); }

    private void OnPickerOpened(object? sender, EventArgs e)
    {
        viewModel?.Picker.Reset();
        NoteFilter.Focus();
        if (viewModel?.Picker.Highlighted is { } open) NoteMatches.ScrollIntoView(open);
    }

    private void OnPickerKeyDown(object? sender, KeyEventArgs e)
    {
        if (viewModel?.Picker is not { } picker) return;
        switch (e.Key)
        {
            case Key.Down: picker.MoveHighlight(1); break;
            case Key.Up: picker.MoveHighlight(-1); break;
            case Key.PageDown: picker.MoveHighlight(8); break;
            case Key.PageUp: picker.MoveHighlight(-8); break;
            case Key.Enter: OpenHighlighted(); break;
            default: return;
        }
        e.Handled = true;
        if (picker.Highlighted is { } note) NoteMatches.ScrollIntoView(note);
    }

    // A tap on the list's empty space or scroll bar isn't a pick.
    private void OnMatchTapped(object? sender, TappedEventArgs e)
    {
        if ((e.Source as Visual)?.FindAncestorOfType<ListBoxItem>(includeSelf: true) is not null) OpenHighlighted();
    }

    private void OpenHighlighted()
    {
        if (viewModel?.Picker.OpenHighlighted() == true) NoteTitle.Flyout?.Hide();
    }

    protected override void OnDataContextChanged(EventArgs e)
    {
        base.OnDataContextChanged(e);
        if (viewModel is not null)
        {
            viewModel.EditorLoadRequested -= LoadEditor;
            viewModel.LineWanted -= editor.GoToLine;
            viewModel.PropertyChanged -= OnViewModelChanged;
        }
        viewModel = DataContext as NotesViewModel;
        if (viewModel is not null)
        {
            viewModel.EditorLoadRequested += LoadEditor;
            viewModel.LineWanted += editor.GoToLine;
            viewModel.PropertyChanged += OnViewModelChanged;
            SendChoices();
            viewModel.ResendToEditor();
        }
    }

    private void OnViewModelChanged(object? sender, System.ComponentModel.PropertyChangedEventArgs e) { if (e.PropertyName == nameof(NotesViewModel.LinkChoices)) SendChoices(); }

    private void LoadEditor(string text, EditorLoad how, int id) => editor.Load(text, how, id, viewModel?.TextFolder);

    private void SendChoices()
    {
        if (viewModel is not null) editor.ShowTargets(viewModel.LinkChoices);
    }
}
