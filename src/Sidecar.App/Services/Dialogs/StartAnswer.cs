namespace Sidecar.App.Services.Dialogs;

/// <summary>How the form for starting a goal was filled in.</summary>
/// <param name="ListFile">Null for a new list.</param>
/// <param name="NewList">What the new list is called.</param>
public sealed record StartAnswer(string Title, string? Lookup, string? ListFile, string? NewList);
