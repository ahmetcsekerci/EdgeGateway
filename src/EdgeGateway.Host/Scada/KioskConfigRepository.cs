using System.Globalization;
using EdgeGateway.Infrastructure.Sqlite;

namespace EdgeGateway.Host.Scada;

/// <summary>Kiosk çalışma zamanı gösterim modu.</summary>
public static class KioskModes
{
    /// <summary>Tek ekran sabitlenir.</summary>
    public const string Single = "single";

    /// <summary>Birden çok ekran otomatik döner.</summary>
    public const string Carousel = "carousel";

    public static bool IsValid(string? value) => value is Single or Carousel;
}

/// <summary>
/// Kaydedilmiş kiosk/çalışma zamanı gösterim profili.
/// Saha panolarının hangi ekranları hangi sırayla göstereceğini tanımlar.
/// </summary>
public sealed class KioskConfig
{
    public string Id { get; set; } = string.Empty;
    public string Name { get; set; } = string.Empty;

    /// <summary><see cref="KioskModes"/>.</summary>
    public string Mode { get; set; } = KioskModes.Single;

    /// <summary>scada_process | executive_dashboard</summary>
    public string LayoutType { get; set; } = "scada_process";

    /// <summary>Gösterilecek düzen kimlikleri (karusel sırası).</summary>
    public List<string> LayoutIds { get; set; } = new();

    /// <summary>Karusel geçiş süresi (saniye).</summary>
    public int RotationIntervalSeconds { get; set; } = 10;

    public bool IsDefault { get; set; }
    public DateTimeOffset UpdatedAt { get; set; }
}

/// <summary><c>kiosk_configs</c> tablosu üzerinde profil kalıcılığı.</summary>
public sealed class KioskConfigRepository
{
    private const string Columns =
        "id, name, mode, layout_type, layout_ids, rotation_interval_seconds, is_default, updated_at";

    private readonly ISqliteConnectionFactory _db;

    public KioskConfigRepository(ISqliteConnectionFactory db) => _db = db;

    public async Task<List<KioskConfig>> GetAllAsync(string? layoutType = null, CancellationToken ct = default)
    {
        using var conn = _db.CreateConnection();
        conn.Open();
        using var cmd = conn.CreateCommand();

        if (string.IsNullOrWhiteSpace(layoutType))
        {
            cmd.CommandText = $"SELECT {Columns} FROM kiosk_configs ORDER BY name";
        }
        else
        {
            cmd.CommandText = $"SELECT {Columns} FROM kiosk_configs WHERE layout_type = @Type ORDER BY name";
            cmd.Parameters.AddWithValue("@Type", layoutType);
        }

        var list = new List<KioskConfig>();
        using var reader = await cmd.ExecuteReaderAsync(ct);
        while (await reader.ReadAsync(ct)) list.Add(Map(reader));
        return list;
    }

    public async Task<KioskConfig?> GetByIdAsync(string id, CancellationToken ct = default)
    {
        using var conn = _db.CreateConnection();
        conn.Open();
        using var cmd = conn.CreateCommand();
        cmd.CommandText = $"SELECT {Columns} FROM kiosk_configs WHERE id = @Id";
        cmd.Parameters.AddWithValue("@Id", id);

        using var reader = await cmd.ExecuteReaderAsync(ct);
        return await reader.ReadAsync(ct) ? Map(reader) : null;
    }

    public async Task<KioskConfig?> GetDefaultAsync(string layoutType, CancellationToken ct = default)
    {
        using var conn = _db.CreateConnection();
        conn.Open();
        using var cmd = conn.CreateCommand();
        cmd.CommandText = $"""
            SELECT {Columns} FROM kiosk_configs
            WHERE layout_type = @Type
            ORDER BY is_default DESC, name
            LIMIT 1
            """;
        cmd.Parameters.AddWithValue("@Type", layoutType);

        using var reader = await cmd.ExecuteReaderAsync(ct);
        return await reader.ReadAsync(ct) ? Map(reader) : null;
    }

    public async Task<KioskConfig> SaveAsync(KioskConfig config, CancellationToken ct = default)
    {
        if (string.IsNullOrWhiteSpace(config.Id))
        {
            config.Id = Guid.NewGuid().ToString("N");
        }
        config.UpdatedAt = DateTimeOffset.UtcNow;

        using var conn = _db.CreateConnection();
        conn.Open();
        using var tx = conn.BeginTransaction();

        using (var cmd = conn.CreateCommand())
        {
            cmd.Transaction = tx;
            cmd.CommandText = """
                INSERT INTO kiosk_configs
                    (id, name, mode, layout_type, layout_ids, rotation_interval_seconds, is_default, updated_at)
                VALUES
                    (@Id, @Name, @Mode, @Type, @Ids, @Interval, @IsDefault, @Updated)
                ON CONFLICT(id) DO UPDATE SET
                    name = excluded.name,
                    mode = excluded.mode,
                    layout_type = excluded.layout_type,
                    layout_ids = excluded.layout_ids,
                    rotation_interval_seconds = excluded.rotation_interval_seconds,
                    is_default = excluded.is_default,
                    updated_at = excluded.updated_at
                """;
            cmd.Parameters.AddWithValue("@Id", config.Id);
            cmd.Parameters.AddWithValue("@Name", config.Name);
            cmd.Parameters.AddWithValue("@Mode", config.Mode);
            cmd.Parameters.AddWithValue("@Type", config.LayoutType);
            cmd.Parameters.AddWithValue("@Ids", SerializeIds(config.LayoutIds));
            cmd.Parameters.AddWithValue("@Interval", Math.Clamp(config.RotationIntervalSeconds, 2, 3600));
            cmd.Parameters.AddWithValue("@IsDefault", config.IsDefault ? 1 : 0);
            cmd.Parameters.AddWithValue("@Updated", config.UpdatedAt.ToString("O", CultureInfo.InvariantCulture));
            await cmd.ExecuteNonQueryAsync(ct);
        }

        if (config.IsDefault)
        {
            using var clear = conn.CreateCommand();
            clear.Transaction = tx;
            clear.CommandText =
                "UPDATE kiosk_configs SET is_default = 0 WHERE layout_type = @Type AND id <> @Id";
            clear.Parameters.AddWithValue("@Type", config.LayoutType);
            clear.Parameters.AddWithValue("@Id", config.Id);
            await clear.ExecuteNonQueryAsync(ct);
        }

        tx.Commit();
        return config;
    }

    public async Task<bool> DeleteAsync(string id, CancellationToken ct = default)
    {
        using var conn = _db.CreateConnection();
        conn.Open();
        using var cmd = conn.CreateCommand();
        cmd.CommandText = "DELETE FROM kiosk_configs WHERE id = @Id";
        cmd.Parameters.AddWithValue("@Id", id);
        return await cmd.ExecuteNonQueryAsync(ct) > 0;
    }

    // --------------------------------------------------------- yardımcılar

    /// <summary>
    /// Düzen kimliklerini basit, ayırıcı temelli metne çevirir.
    /// (GUID "N" biçimi yalnızca hex karakter içerdiğinden '|' güvenli bir ayırıcıdır;
    /// JSON serileştirme AOT bağlamı gerektirmesin diye tercih edilmedi.)
    /// </summary>
    private static string SerializeIds(IEnumerable<string> ids) =>
        string.Join('|', ids.Where(x => !string.IsNullOrWhiteSpace(x)));

    private static List<string> DeserializeIds(string raw)
    {
        if (string.IsNullOrWhiteSpace(raw) || raw == "[]") return new List<string>();
        return raw.Split('|', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries).ToList();
    }

    private static KioskConfig Map(Microsoft.Data.Sqlite.SqliteDataReader r) => new()
    {
        Id = r.GetString(0),
        Name = r.GetString(1),
        Mode = r.GetString(2),
        LayoutType = r.GetString(3),
        LayoutIds = DeserializeIds(r.GetString(4)),
        RotationIntervalSeconds = r.GetInt32(5),
        IsDefault = r.GetInt32(6) != 0,
        UpdatedAt = DateTimeOffset.Parse(r.GetString(7), CultureInfo.InvariantCulture, DateTimeStyles.RoundtripKind),
    };
}
