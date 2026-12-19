using System.ComponentModel;
using CommunityToolkit.Mvvm.Input;

namespace Sidecar.App.ViewModels;

/// <summary>A part of the window that says what it did, and can take the last of it back.</summary>
public interface ITellsWhatHappened : INotifyPropertyChanged
{
    /// <summary>What it last did, until something else happens there.</summary>
    string? Notice { get; }
    bool CanUndo { get; }
    IRelayCommand UndoCommand { get; }

    /// <summary>Raised with each thing to say, and whether it can be undone.</summary>
    event Action<string, bool>? Said;
}
