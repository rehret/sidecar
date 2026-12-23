using Avalonia.Threading;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;

namespace Sidecar.App.ViewModels;

/// <summary>
/// The one line that says what just happened, anywhere in the window. It goes away by itself;
/// the last change can still be undone after that, with Ctrl+Z.
/// </summary>
public sealed partial class NoticeLineViewModel : ObservableObject
{
    private readonly DispatcherTimer timer = new() { Interval = TimeSpan.FromSeconds(8) };
    private ITellsWhatHappened? last;   // whose change Undo takes back
    private string? lastSaid;

    /// <param name="parts">Every part of the window that says what it did.</param>
    public NoticeLineViewModel(IEnumerable<ITellsWhatHappened> parts)
    {
        timer.Tick += (_, _) => Hide();
        foreach (var part in parts) Follow(part);
    }

    [ObservableProperty] private string? text;
    [ObservableProperty] private bool offersUndo;

    private void Follow(ITellsWhatHappened part)
    {
        part.Said += (said, undoes) =>
        {
            if (undoes) (last, lastSaid) = (part, said);
            Show(said, undoes);
        };
        part.PropertyChanged += (_, e) => { if (e.PropertyName == nameof(part.Notice) && part.Notice is null && last == part) Forget(); };
    }

    /// <summary>A part changed something without saying so. What another part did isn't the last change anymore.</summary>
    public void ChangedBy(ITellsWhatHappened part) { if (last != part) Forget(); }

    private void Show(string said, bool undoes)
    {
        (Text, OffersUndo) = (said, undoes);
        Release();
    }

    /// <summary>Takes the line away, but not the way back.</summary>
    public void Hide()
    {
        timer.Stop();
        (Text, OffersUndo) = (null, false);
    }

    /// <summary>Stays while the pointer is on it.</summary>
    public void Hold() => timer.Stop();

    public void Release()
    {
        timer.Stop();
        if (Text is not null) timer.Start();
    }

    private void Forget()
    {
        (last, lastSaid) = (null, null);
        Hide();
    }

    [RelayCommand]
    public void Undo()
    {
        if (last is not { CanUndo: true } part) return;
        var said = lastSaid;
        part.UndoCommand.Execute(null);
        if (!part.CanUndo) Show($"Undone: {said}", false);   // else it said why it couldn't
    }
}
