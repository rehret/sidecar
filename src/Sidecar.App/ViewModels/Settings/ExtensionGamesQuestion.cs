using Sidecar.App.Services.Dialogs;

namespace Sidecar.App.ViewModels.Settings;

/// <summary>The question asked when an extension is added: every game, or only the open one.</summary>
public static class ExtensionGamesQuestion
{
    /// <summary>Every game when no game is open, else what was answered; null when the question was closed.</summary>
    public static async Task<ChosenGames?> AskAsync(IQuestions questions, string? gameFolder, string? gameName)
    {
        if (gameFolder is null || gameName is null) return new ChosenGames(null);
        var choice = await questions.Choose("Add extension", $"Use it in every game, or only in {gameName}?", "Every game", $"Only in {gameName}");
        return choice switch
        {
            0 => new ChosenGames(null),
            1 => new ChosenGames([gameFolder]),
            _ => null,
        };
    }
}
