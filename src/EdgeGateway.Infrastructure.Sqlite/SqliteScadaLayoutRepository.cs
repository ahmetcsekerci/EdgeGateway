using System.Globalization;
using EdgeGateway.Core.Abstractions;
using EdgeGateway.Core.Models;
using Microsoft.Data.Sqlite;

namespace EdgeGateway.Infrastructure.Sqlite;

/// <summary>
/// <c>scada_layouts</c> tablosu üzerinde ekran/pano düzenlerini yöneten depo.
/// Ham ADO.NET kullanılır (Dapper.AOT'un TEXT→DateTimeOffset dönüşüm kısıtı yok).
/// </summary>
public sealed class SqliteScadaLayoutRepository : IScadaLayoutRepository
{
    private const string Columns = "id, name, type, is_default, layout_json, updated_at";

    private readonly ISqliteConnectionFactory _db;

    public SqliteScadaLayoutRepository(ISqliteConnectionFactory db) => _db = db;

    /// <inheritdoc />
    public async Task<List<ScadaLayout>> GetAllAsync(string? type = null, CancellationToken ct = default)
    {
        using var conn = _db.CreateConnection();
        conn.Open();
        using var cmd = conn.CreateCommand();

        if (string.IsNullOrWhiteSpace(type))
        {
            cmd.CommandText = $"SELECT {Columns} FROM scada_layouts ORDER BY type, name";
        }
        else
        {
            cmd.CommandText = $"SELECT {Columns} FROM scada_layouts WHERE type = @Type ORDER BY name";
            cmd.Parameters.AddWithValue("@Type", type);
        }

        var results = new List<ScadaLayout>();
        using var reader = await cmd.ExecuteReaderAsync(ct);
        while (await reader.ReadAsync(ct))
        {
            results.Add(Map(reader));
        }

        return results;
    }

    /// <inheritdoc />
    public async Task<ScadaLayout?> GetByIdAsync(string id, CancellationToken ct = default)
    {
        using var conn = _db.CreateConnection();
        conn.Open();
        using var cmd = conn.CreateCommand();
        cmd.CommandText = $"SELECT {Columns} FROM scada_layouts WHERE id = @Id";
        cmd.Parameters.AddWithValue("@Id", id);

        using var reader = await cmd.ExecuteReaderAsync(ct);
        return await reader.ReadAsync(ct) ? Map(reader) : null;
    }

    /// <inheritdoc />
    public async Task<ScadaLayout?> GetDefaultAsync(string type, CancellationToken ct = default)
    {
        using var conn = _db.CreateConnection();
        conn.Open();
        using var cmd = conn.CreateCommand();
        // Varsayılan işaretli yoksa aynı tipteki ilk düzene düş.
        cmd.CommandText = $"""
            SELECT {Columns} FROM scada_layouts
            WHERE type = @Type
            ORDER BY is_default DESC, name
            LIMIT 1
            """;
        cmd.Parameters.AddWithValue("@Type", type);

        using var reader = await cmd.ExecuteReaderAsync(ct);
        return await reader.ReadAsync(ct) ? Map(reader) : null;
    }

    /// <inheritdoc />
    public async Task<ScadaLayout> SaveAsync(ScadaLayout layout, CancellationToken ct = default)
    {
        if (string.IsNullOrWhiteSpace(layout.Id))
        {
            layout.Id = Guid.NewGuid().ToString("N");
        }

        layout.UpdatedAt = DateTimeOffset.UtcNow;

        using var conn = _db.CreateConnection();
        conn.Open();
        using var tx = conn.BeginTransaction();

        using (var cmd = conn.CreateCommand())
        {
            cmd.Transaction = tx;
            cmd.CommandText = """
                INSERT INTO scada_layouts (id, name, type, is_default, layout_json, updated_at)
                VALUES (@Id, @Name, @Type, @IsDefault, @LayoutJson, @UpdatedAt)
                ON CONFLICT(id) DO UPDATE SET
                    name = excluded.name,
                    type = excluded.type,
                    is_default = excluded.is_default,
                    layout_json = excluded.layout_json,
                    updated_at = excluded.updated_at
                """;
            cmd.Parameters.AddWithValue("@Id", layout.Id);
            cmd.Parameters.AddWithValue("@Name", layout.Name);
            cmd.Parameters.AddWithValue("@Type", layout.Type);
            cmd.Parameters.AddWithValue("@IsDefault", layout.IsDefault ? 1 : 0);
            cmd.Parameters.AddWithValue("@LayoutJson", layout.LayoutJson);
            cmd.Parameters.AddWithValue("@UpdatedAt", Iso(layout.UpdatedAt));
            await cmd.ExecuteNonQueryAsync(ct);
        }

        // Tip başına yalnızca tek varsayılan olabilir.
        if (layout.IsDefault)
        {
            using var clear = conn.CreateCommand();
            clear.Transaction = tx;
            clear.CommandText = "UPDATE scada_layouts SET is_default = 0 WHERE type = @Type AND id <> @Id";
            clear.Parameters.AddWithValue("@Type", layout.Type);
            clear.Parameters.AddWithValue("@Id", layout.Id);
            await clear.ExecuteNonQueryAsync(ct);
        }

        tx.Commit();
        return layout;
    }

    /// <inheritdoc />
    public async Task<bool> DeleteAsync(string id, CancellationToken ct = default)
    {
        using var conn = _db.CreateConnection();
        conn.Open();
        using var cmd = conn.CreateCommand();
        cmd.CommandText = "DELETE FROM scada_layouts WHERE id = @Id";
        cmd.Parameters.AddWithValue("@Id", id);
        return await cmd.ExecuteNonQueryAsync(ct) > 0;
    }

    /// <inheritdoc />
    public async Task<bool> SetDefaultAsync(string id, CancellationToken ct = default)
    {
        var layout = await GetByIdAsync(id, ct);
        if (layout is null) return false;

        using var conn = _db.CreateConnection();
        conn.Open();
        using var tx = conn.BeginTransaction();

        using (var clear = conn.CreateCommand())
        {
            clear.Transaction = tx;
            clear.CommandText = "UPDATE scada_layouts SET is_default = 0 WHERE type = @Type";
            clear.Parameters.AddWithValue("@Type", layout.Type);
            await clear.ExecuteNonQueryAsync(ct);
        }

        using (var set = conn.CreateCommand())
        {
            set.Transaction = tx;
            set.CommandText = "UPDATE scada_layouts SET is_default = 1 WHERE id = @Id";
            set.Parameters.AddWithValue("@Id", id);
            await set.ExecuteNonQueryAsync(ct);
        }

        tx.Commit();
        return true;
    }

    // ---------------- yardımcılar ----------------

    private static string Iso(DateTimeOffset value) =>
        value.ToString("O", CultureInfo.InvariantCulture);

    private static ScadaLayout Map(SqliteDataReader r) => new()
    {
        Id = r.GetString(0),
        Name = r.GetString(1),
        Type = r.GetString(2),
        IsDefault = r.GetInt32(3) != 0,
        LayoutJson = r.GetString(4),
        UpdatedAt = DateTimeOffset.Parse(r.GetString(5), CultureInfo.InvariantCulture, DateTimeStyles.RoundtripKind),
    };
}
