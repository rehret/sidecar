using System.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using Sidecar.App.ViewModels;

namespace Sidecar.App.Tests;

public sealed class NoticeLineViewModelTests
{
    private sealed class Part : ITellsWhatHappened
    {
        private bool refuses;
        public Part() => UndoCommand = new RelayCommand(() => { if (!refuses) { Undone++; Clear(); } });
        public int Undone { get; private set; }
        public string? Notice { get; private set; }
        public bool CanUndo { get; private set; }
        public IRelayCommand UndoCommand { get; }
        public event Action<string, bool>? Said;
        public event PropertyChangedEventHandler? PropertyChanged;
        public void Say(string text, bool undoes = true, bool refusing = false)
        {
            (Notice, CanUndo, refuses) = (text, undoes, refusing);
            Said?.Invoke(text, undoes);
        }
        public void Copy() => Said?.Invoke("Copied", false);
        public void Clear()
        {
            (Notice, CanUndo) = (null, false);
            PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(nameof(Notice)));
        }
    }

    private readonly Part lists = new(), cards = new();
    private readonly NoticeLineViewModel line = new();

    public NoticeLineViewModelTests()
    {
        line.Follow(lists);
        line.Follow(cards);
    }

    [Fact]
    public void The_last_change_can_be_undone_after_the_line_is_gone()
    {
        lists.Say("One");
        cards.Say("Two");
        Assert.Equal(("Two", true), (line.Text, line.OffersUndo));
        line.Hide();
        Assert.Null(line.Text);
        line.Undo();
        Assert.Equal((0, 1), (lists.Undone, cards.Undone));
        Assert.Equal(("Undone: Two", false), (line.Text, line.OffersUndo));
        line.Undo();   // only the last change, never an older one by surprise
        Assert.Equal((0, 1), (lists.Undone, cards.Undone));
    }

    [Fact]
    public void Copying_says_so_and_keeps_the_way_back()
    {
        lists.Say("One");
        cards.Copy();
        Assert.Equal(("Copied", false), (line.Text, line.OffersUndo));
        line.Undo();
        Assert.Equal(1, lists.Undone);
    }

    [Fact]
    public void A_change_that_says_nothing_ends_the_way_back_to_an_older_one()
    {
        cards.Say("One");
        line.ChangedBy(lists);
        line.Undo();
        Assert.Equal((0, null), (cards.Undone, line.Text));
    }

    [Fact]
    public void An_undo_that_did_not_work_does_not_claim_it_did()
    {
        lists.Say("One", refusing: true);
        line.Undo();
        Assert.Equal("One", line.Text);
    }
}
