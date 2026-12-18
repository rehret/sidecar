namespace Sidecar.Core.Journals;

/// <summary>A playthrough's journal.</summary>
/// <param name="Entries">Latest first: by date, and on one day the one furthest down the file. Those without a date come last.</param>
/// <param name="Readable">False when the file couldn't be read, so nothing may be written to it either.</param>
public sealed record Journal(IReadOnlyList<JournalEntry> Entries, IReadOnlyList<string> Problems, bool Readable = true);
