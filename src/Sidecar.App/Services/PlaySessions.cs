using Sidecar.Core.Config;

namespace Sidecar.App.Services;

/// <summary>When each playthrough was played, kept while Sidecar runs. The window saves it in window.json.</summary>
public sealed class PlaySessions(Func<DateTime> clock)
{
    private Dictionary<string, PlayRecord> records = new(StringComparer.OrdinalIgnoreCase);

    /// <summary>Something changed; true when it's worth saving at once, such as a new session.</summary>
    public event Action<bool>? Changed;

    public IReadOnlyDictionary<string, PlayRecord> Records
    {
        get => new Dictionary<string, PlayRecord>(records);
        set => records = value.Where(r => r.Value is not null).ToDictionary(r => r.Key, r => r.Value, StringComparer.OrdinalIgnoreCase);
    }

    public static string BuildKey(string game, string playthrough) => $"{game}/{playthrough}";

    public PlayRecord FindRecord(string key) => records.GetValueOrDefault(key) ?? new PlayRecord();

    public void SetRecord(string key, PlayRecord record)
    {
        var before = FindRecord(key);
        if (before == record) return;
        records[key] = record;
        Changed?.Invoke(before.Current?.Start != record.Current?.Start || before.Current?.Written != record.Current?.Written || before.Previous != record.Previous);
    }

    /// <summary>Notes that the playthrough was used now. True when that started a session.</summary>
    public bool RecordUse(string key, string? pageTitle = null, string? pageUrl = null, string? pageHome = null)
    {
        var starts = FindRecord(key).Now(clock()) is null;
        SetRecord(key, FindRecord(key).Active(clock(), pageTitle, pageUrl, pageHome));
        return starts;
    }

    /// <summary>Drops what's gone, so a new playthrough in the same folder doesn't take over its record.</summary>
    public void KeepExisting(Func<string, string, bool> exists) =>
        records = records.Where(r => r.Key.IndexOf('/') is var at and > 0 && exists(r.Key[..at], r.Key[(at + 1)..])).ToDictionary(StringComparer.OrdinalIgnoreCase);

    /// <summary>Follows games whose folders were renamed. One that was moved wins over what a deleted game left under that name.</summary>
    public void FollowRenamedGames(Func<string, string?> folderNow) =>
        records = records.Select(r => (Game: r.Key[..Math.Max(0, r.Key.IndexOf('/'))], Tail: r.Key[Math.Max(0, r.Key.IndexOf('/'))..], r.Value))
            .GroupBy(r => (folderNow(r.Game) ?? r.Game) + r.Tail, StringComparer.OrdinalIgnoreCase)
            .ToDictionary(g => g.Key, g => g.OrderBy(r => !string.Equals(folderNow(r.Game) ?? r.Game, r.Game, StringComparison.OrdinalIgnoreCase)).Last().Value, StringComparer.OrdinalIgnoreCase);
}
