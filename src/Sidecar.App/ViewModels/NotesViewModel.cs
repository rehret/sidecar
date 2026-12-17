using CommunityToolkit.Mvvm.ComponentModel;
using Sidecar.Core.Config;

namespace Sidecar.App.ViewModels;

/// <summary>The notes panel. Filled in by the notes phase.</summary>
public sealed partial class NotesViewModel(Action<string> report) : ObservableObject
{
    [ObservableProperty] private GameEntry? game;

    public void Show(GameEntry? entry) => Game = entry;

    internal void Report(string message) => report(message);
}
