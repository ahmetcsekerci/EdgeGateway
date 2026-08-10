using System.Collections.Concurrent;

namespace EdgeGateway.Host.Scada;

/// <summary>
/// Sunucu tarafında zorunlu Select-Before-Operate (SBO) belirteç (token) deposu.
///
/// Kontrol yazması iki adımlıdır: önce "select" (arm) → sunucu tek kullanımlık,
/// süreli bir belirteç üretir; ardından "operate" (write) yalnızca GEÇERLİ ve
/// aynı etiket/değer/kullanıcı için üretilmiş bir belirteçle kabul edilir. Böylece
/// kör (tek adımlı) yazma sunucu düzeyinde engellenir — istemci onayına güvenilmez.
/// </summary>
public sealed class SboTokenStore
{
    /// <summary>Bir seçimin (arm) geçerlilik süresi.</summary>
    public static readonly TimeSpan Ttl = TimeSpan.FromSeconds(30);

    private sealed record Selection(long TagRowId, double Value, string User, DateTimeOffset ExpiresAt);

    private readonly ConcurrentDictionary<string, Selection> _tokens = new(StringComparer.Ordinal);

    /// <summary>Bir yazma niyetini kaydeder ve tek kullanımlık belirteç döndürür.</summary>
    public (string Token, int ExpiresInSeconds) Select(long tagRowId, double value, string user)
    {
        Cleanup();
        var token = Guid.NewGuid().ToString("N");
        _tokens[token] = new Selection(tagRowId, value, user, DateTimeOffset.UtcNow + Ttl);
        return (token, (int)Ttl.TotalSeconds);
    }

    /// <summary>
    /// Belirteci doğrular ve tüketir (tek kullanımlık). Belirteç yoksa, süresi
    /// dolmuşsa ya da etiket/değer/kullanıcı uyuşmuyorsa <c>false</c> döner.
    /// </summary>
    public bool TryConsume(string? token, long tagRowId, double value, string user)
    {
        Cleanup();
        if (string.IsNullOrEmpty(token) || !_tokens.TryRemove(token, out var sel))
        {
            return false;
        }
        return sel.TagRowId == tagRowId
            && Math.Abs(sel.Value - value) < 1e-9
            && string.Equals(sel.User, user, StringComparison.Ordinal)
            && sel.ExpiresAt > DateTimeOffset.UtcNow;
    }

    private void Cleanup()
    {
        var now = DateTimeOffset.UtcNow;
        foreach (var kv in _tokens)
        {
            if (kv.Value.ExpiresAt <= now)
            {
                _tokens.TryRemove(kv.Key, out _);
            }
        }
    }
}
