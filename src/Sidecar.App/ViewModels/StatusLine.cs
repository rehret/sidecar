using CommunityToolkit.Mvvm.ComponentModel;

namespace Sidecar.App.ViewModels;

/// <summary>The line at the bottom of the window: what went wrong, or what happened that the screen doesn't show.</summary>
public sealed partial class StatusLine : ObservableObject
{
    [ObservableProperty] private string? message;
}
