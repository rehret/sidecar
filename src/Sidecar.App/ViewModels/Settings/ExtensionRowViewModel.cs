using CommunityToolkit.Mvvm.Input;
using Sidecar.Core.Extensions;

namespace Sidecar.App.ViewModels.Settings;

/// <summary>One extension in the list on General: what it is, where it runs, and its switch.</summary>
public sealed partial class ExtensionRowViewModel(ExtensionConfig extension, string gamesText, ExtensionsViewModel owner)
{
    public string Name => extension.Name;
    public string Details => extension.Version is { } version ? $"{version}, {gamesText}" : gamesText;
    public string Source => extension.Store is { } id ? $"Chrome Web Store: {id}" : "From a folder";
    /// <summary>Its folder's name, which is how the list finds it.</summary>
    public string FolderName => extension.FolderName;
    public List<string>? Games => extension.Games;

    /// <summary>On wherever it's set to run; switching it off stops it everywhere.</summary>
    public bool IsOn
    {
        get => !extension.Off;
        set { if (value == extension.Off) _ = owner.SetOnAsync(this, value); }
    }

    [RelayCommand] private Task ChooseGames() => owner.ChooseGamesAsync(this);
    [RelayCommand] private Task Remove() => owner.RemoveAsync(this);
}
