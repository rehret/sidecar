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

    public static string Key(string game, string playthrough) => $"{game}/{playthrough}";

    public PlayRecord For(string key) => records.GetValueOrDefault(key) ?? new PlayRecord();

    public void Set(string key, PlayRecord record)
    {
        var before = For(key);
        if (before == record) return;
        records[key] = record;
        Changed?.Invoke(before.Current?.Start != record.Current?.Start || before.Current?.Written != record.Current?.Written || before.Previous != record.Previous);
    }

    /// <summary>Notes that the playthrough was used now. True when that started a session.</summary>
    public bool Used(string key, string? pageTitle = null, string? pageUrl = null)
    {
        var starts = For(key).Now(clock()) is null;
        Set(key, For(key).Active(clock(), pageTitle, pageUrl));
        return starts;
    }

    /// <summary>Follows games whose folders were renamed.</summary>
    public void Renamed(Func<string, string?> folderNow) =>
        records = records.Select(r => (Game: r.Key[..Math.Max(0, r.Key.IndexOf('/'))], Tail: r.Key[Math.Max(0, r.Key.IndexOf('/'))..], r.Value))
            .GroupBy(r => (folderNow(r.Game) ?? r.Game) + r.Tail, StringComparer.OrdinalIgnoreCase)
            .ToDictionary(g => g.Key, g => g.Last().Value, StringComparer.OrdinalIgnoreCase);
}
