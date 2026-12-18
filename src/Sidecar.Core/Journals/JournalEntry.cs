using Sidecar.Core.Yaml;

namespace Sidecar.Core.Journals;

/// <summary>What was written about one session. Its whole content is its identity: entries have no id.</summary>
/// <param name="DateText">The date as the file has it, which may not be one.</param>
public sealed record JournalEntry(string DateText, string Happened, string Next)
{
    public JournalEntry(DateOnly date, string happened, string next) : this(Day.Text(date), Clean(happened), Clean(next)) { }

    public DateOnly? Date => Day.Parse(DateText);

    public static string Clean(string? text) => (text ?? "").Replace("\r\n", "\n").Trim();
}
