using Sidecar.Core.Config;
using Sidecar.Core.IO;

namespace Sidecar.Core.Reference;

/// <summary>One thing that what was copied can become. A page has an address, anything else a file's contents.</summary>
/// <param name="Suggestion">A title taken from what was copied, if there's one in it.</param>
public sealed record PasteChoice(ReferenceKind Kind, string Extension, byte[] Data, string? Url = null, string? Suggestion = null)
{
    private const int LongestSuggestion = 70;

    /// <summary>The likeliest first. A table comes before the picture that spreadsheets copy along with it.</summary>
    public static IReadOnlyList<PasteChoice> For(string? text, byte[]? picture)
    {
        var choices = new List<PasteChoice>();
        text = string.IsNullOrWhiteSpace(text) ? null : text;
        if (text is not null && CsvTable.FromCopied(text) is { } table) choices.Add(new(ReferenceKind.Table, ".csv", table.ToBytes()));
        if (text?.Trim() is { } url && !url.Any(char.IsWhiteSpace) && GameLibrary.IsWebUrl(url)) choices.Add(new(ReferenceKind.Page, "", [], url, new Uri(url).Host));
        if (picture is not null && ImageFile.ExtensionOf(picture) is { } extension) choices.Add(new(ReferenceKind.Picture, extension, picture));
        if (text is not null) choices.Add(new(ReferenceKind.Text, ".md", TextFile.Encode(text.Replace("\r\n", "\n").Trim('\n') + "\n", TextFormat.Default), null, FirstLine(text)));
        return choices;
    }

    /// <summary>A short first line, or a heading, is usually the title.</summary>
    private static string? FirstLine(string text)
    {
        var line = text.Split('\n').Select(l => l.Trim().TrimStart('#', '*', '-', '>', ' ').TrimEnd('*', ':', ' ')).FirstOrDefault(l => l.Length > 0);
        return line is { Length: <= LongestSuggestion } ? line : null;
    }
}
