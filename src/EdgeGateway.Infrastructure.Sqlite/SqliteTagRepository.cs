using System.Globalization;
using Dapper;
using EdgeGateway.Core.Abstractions;
using EdgeGateway.Core.Models;

namespace EdgeGateway.Infrastructure.Sqlite;

/// <summary>
/// <c>Tags</c> tablosu üzerinde etiket tanımlarını okuyup yazan depo.
///
/// NOT: Okumalar <see cref="TagRowDto"/> üzerinden yapılır — Dapper.AOT'un
/// üretilmiş row factory'si TEXT sütunları doğrudan <see cref="DateTimeOffset"/>'a
/// çeviremez ve <see cref="InvalidCastException"/> fırlatır.
/// </summary>
public sealed class SqliteTagRepository : ITagRepository
{
    private const string SelectColumns =
        "Id, TagId, Name, Description, Unit, Enabled, AssetId, DeviceId, SemanticRole, CanonicalPath, ScanClassId, HistorianPolicyId, StaleAfterMs, Metadata, ConfigurationVersion, ConfigurationFingerprint, " +
        "Address, DataType, Protocol, AdapterInstance, ScanRateMs, Deadband, " +
        "IsCalculated, Expression, Writable, " +
        "RawMin, RawMax, ScaledMin, ScaledMax, " +
        "CreatedAt, UpdatedAt";

    /// <summary>INSERT/UPDATE için ortak parametre listesi.</summary>
    private const string InsertColumns =
        "TagId, Name, Description, Unit, Enabled, AssetId, DeviceId, SemanticRole, " +
        "Address, DataType, Protocol, AdapterInstance, ScanRateMs, Deadband, " +
        "IsCalculated, Expression, Writable, " +
        "RawMin, RawMax, ScaledMin, ScaledMax, " +
        "CreatedAt, UpdatedAt";

    private const string InsertValues =
        "@TagId, @Name, @Description, @Unit, @Enabled, @AssetId, @DeviceId, @SemanticRole, " +
        "@Address, @DataType, @Protocol, @AdapterInstance, @ScanRateMs, @Deadband, " +
        "@IsCalculated, @Expression, @Writable, " +
        "@RawMin, @RawMax, @ScaledMin, @ScaledMax, " +
        "@CreatedAt, @UpdatedAt";

    private readonly ISqliteConnectionFactory _connectionFactory;

    public SqliteTagRepository(ISqliteConnectionFactory connectionFactory)
    {
        _connectionFactory = connectionFactory;
    }

    /// <inheritdoc />
    public async Task<IReadOnlyList<TagDefinition>> GetAllAsync(CancellationToken cancellationToken = default)
    {
        using var connection = _connectionFactory.CreateConnection();

        var rows = await connection.QueryAsync<TagRowDto>(
            $"""
            SELECT {SelectColumns}
            FROM Tags
            ORDER BY TagId ASC;
            """);

        return rows.Select(r => r.ToTagDefinition()).ToList();
    }

    /// <inheritdoc />
    public async Task<TagDefinition?> GetByIdAsync(long id, CancellationToken cancellationToken = default)
    {
        using var connection = _connectionFactory.CreateConnection();

        var row = await connection.QuerySingleOrDefaultAsync<TagRowDto>(
            $"""
            SELECT {SelectColumns}
            FROM Tags
            WHERE Id = @Id;
            """,
            new { Id = id });

        return row?.ToTagDefinition();
    }

    /// <inheritdoc />
    public async Task<TagDefinition?> GetByTagIdAsync(string tagId, CancellationToken cancellationToken = default)
    {
        using var connection = _connectionFactory.CreateConnection();

        var row = await connection.QuerySingleOrDefaultAsync<TagRowDto>(
            $"""
            SELECT {SelectColumns}
            FROM Tags
            WHERE TagId = @TagId;
            """,
            new { TagId = tagId });

        return row?.ToTagDefinition();
    }

    /// <inheritdoc />
    public async Task<long> AddAsync(TagDefinition tag, CancellationToken cancellationToken = default)
    {
        using var connection = _connectionFactory.CreateConnection();

        var now = DateTimeOffset.UtcNow;
        tag.CreatedAt = now;
        tag.UpdatedAt = now;

        // Dapper.AOT DAP018: Parametrelerin algilanabilmesi icin raw string literal ve
        // inline anonymous object kullanilir. Interpolated-constant-string'de source-gen
        // parametreleri tespit edemez.
        return await connection.ExecuteScalarAsync<long>(
            """
            INSERT INTO Tags (TagId, Name, Description, Unit, Enabled, AssetId, DeviceId, SemanticRole, CanonicalPath, ScanClassId, HistorianPolicyId, StaleAfterMs, Metadata, ConfigurationVersion, ConfigurationFingerprint, Address, DataType, Protocol, AdapterInstance, ScanRateMs, Deadband, IsCalculated, Expression, Writable, RawMin, RawMax, ScaledMin, ScaledMax, CreatedAt, UpdatedAt)
            VALUES (@TagId, @Name, @Description, @Unit, @Enabled, @AssetId, @DeviceId, @SemanticRole, @CanonicalPath, @ScanClassId, @HistorianPolicyId, @StaleAfterMs, @Metadata, @ConfigurationVersion, @ConfigurationFingerprint, @Address, @DataType, @Protocol, @AdapterInstance, @ScanRateMs, @Deadband, @IsCalculated, @Expression, @Writable, @RawMin, @RawMax, @ScaledMin, @ScaledMax, @CreatedAt, @UpdatedAt);
            SELECT last_insert_rowid();
            """,
            new
            {
                tag.TagId,
                tag.Name,
                tag.Description,
                tag.Unit,
                tag.Enabled,
                tag.AssetId,
                tag.DeviceId,
                tag.SemanticRole,
                tag.CanonicalPath,
                tag.ScanClassId,
                tag.HistorianPolicyId,
                tag.StaleAfterMs,
                tag.Metadata,
                tag.ConfigurationVersion,
                tag.ConfigurationFingerprint,
                tag.Address,
                tag.DataType,
                tag.Protocol,
                tag.AdapterInstance,
                tag.ScanRateMs,
                tag.Deadband,
                tag.IsCalculated,
                tag.Expression,
                tag.Writable,
                tag.RawMin,
                tag.RawMax,
                tag.ScaledMin,
                tag.ScaledMax,
                CreatedAt = tag.CreatedAt.ToString("O", CultureInfo.InvariantCulture),
                UpdatedAt = tag.UpdatedAt.ToString("O", CultureInfo.InvariantCulture),
            });
    }

    /// <inheritdoc />
    public async Task<bool> UpdateAsync(TagDefinition tag, CancellationToken cancellationToken = default)
    {
        using var connection = _connectionFactory.CreateConnection();

        tag.UpdatedAt = DateTimeOffset.UtcNow;

        // Dapper.AOT DAP018: Parametrelerin algilanabilmesi icin inline anonymous object
        // kullanilir. ToParameters() yardimcisi object dondurdugu icin source-gen statik
        // analiz yapamaz.
        var affected = await connection.ExecuteAsync(
            """
            UPDATE Tags
            SET TagId = @TagId,
                Name = @Name,
                Description = @Description,
                Unit = @Unit,
                Enabled = @Enabled,
                AssetId = @AssetId,
                DeviceId = @DeviceId,
                SemanticRole = @SemanticRole,
                CanonicalPath = @CanonicalPath,
                ScanClassId = @ScanClassId,
                HistorianPolicyId = @HistorianPolicyId,
                StaleAfterMs = @StaleAfterMs,
                Metadata = @Metadata,
                ConfigurationVersion = ConfigurationVersion + 1,
                ConfigurationFingerprint = @ConfigurationFingerprint,
                Address = @Address,
                DataType = @DataType,
                Protocol = @Protocol,
                AdapterInstance = @AdapterInstance,
                ScanRateMs = @ScanRateMs,
                Deadband = @Deadband,
                IsCalculated = @IsCalculated,
                Expression = @Expression,
                Writable = @Writable,
                RawMin = @RawMin,
                RawMax = @RawMax,
                ScaledMin = @ScaledMin,
                ScaledMax = @ScaledMax,
                UpdatedAt = @UpdatedAt
            WHERE Id = @Id;
            """,
            new
            {
                Id = tag.Id ?? 0,
                tag.TagId,
                tag.Name,
                tag.Description,
                tag.Unit,
                tag.Enabled,
                tag.AssetId,
                tag.DeviceId,
                tag.SemanticRole,
                tag.CanonicalPath,
                tag.ScanClassId,
                tag.HistorianPolicyId,
                tag.StaleAfterMs,
                tag.Metadata,
                tag.ConfigurationFingerprint,
                tag.Address,
                tag.DataType,
                tag.Protocol,
                tag.AdapterInstance,
                tag.ScanRateMs,
                tag.Deadband,
                tag.IsCalculated,
                tag.Expression,
                tag.Writable,
                tag.RawMin,
                tag.RawMax,
                tag.ScaledMin,
                tag.ScaledMax,
                UpdatedAt = tag.UpdatedAt.ToString("O", CultureInfo.InvariantCulture),
            });

        return affected > 0;
    }

    /// <inheritdoc />
    public async Task<bool> DeleteAsync(long id, CancellationToken cancellationToken = default)
    {
        using var connection = _connectionFactory.CreateConnection();

        var affected = await connection.ExecuteAsync(
            "DELETE FROM Tags WHERE Id = @Id;",
            new { Id = id });

        return affected > 0;
    }

    /// <inheritdoc />
    public async Task<int> BulkUpsertAsync(IReadOnlyList<TagDefinition> tags, CancellationToken cancellationToken = default)
    {
        if (tags.Count == 0)
        {
            return 0;
        }

        using var connection = _connectionFactory.CreateConnection();
        connection.Open();
        using var transaction = connection.BeginTransaction();

        var now = DateTimeOffset.UtcNow;
        var count = 0;

        try
        {
            const string sql = $"""
                INSERT INTO Tags ({InsertColumns})
                VALUES ({InsertValues})
                ON CONFLICT(TagId) DO UPDATE SET
                    Name = excluded.Name,
                    Description = excluded.Description,
                    Unit = excluded.Unit,
                    Enabled = excluded.Enabled,
                    AssetId = excluded.AssetId,
                    DeviceId = excluded.DeviceId,
                    SemanticRole = excluded.SemanticRole,
                    Address = excluded.Address,
                    DataType = excluded.DataType,
                    Protocol = excluded.Protocol,
                    AdapterInstance = excluded.AdapterInstance,
                    ScanRateMs = excluded.ScanRateMs,
                    Deadband = excluded.Deadband,
                    IsCalculated = excluded.IsCalculated,
                    Expression = excluded.Expression,
                    Writable = excluded.Writable,
                    UpdatedAt = excluded.UpdatedAt;
                """;

            foreach (var tag in tags)
            {
                cancellationToken.ThrowIfCancellationRequested();

                tag.CreatedAt = now;
                tag.UpdatedAt = now;
                count += await connection.ExecuteAsync(sql, ToParameters(tag), transaction);
            }

            transaction.Commit();
            return count;
        }
        catch
        {
            try
            {
                transaction.Rollback();
            }
            catch
            {
                // İkincil hata; asıl hatayı yutmayız.
            }

            throw;
        }
    }

    /// <summary>
    /// Zaman damgalarını ISO-8601 ("O") metne çevirerek parametre nesnesi üretir.
    /// Yazma tarafında da DateTimeOffset doğrudan geçilmez; okuma tarafıyla
    /// aynı biçimin korunması garanti edilir.
    /// </summary>
    private static object ToParameters(TagDefinition tag, bool includeId = false)
    {
        var createdAt = tag.CreatedAt.ToString("O", CultureInfo.InvariantCulture);
        var updatedAt = tag.UpdatedAt.ToString("O", CultureInfo.InvariantCulture);

        if (includeId)
        {
            return new
            {
                Id = tag.Id ?? 0,
                tag.TagId,
                tag.Name,
                tag.Description,
                tag.Unit,
                tag.Enabled,
                tag.AssetId,
                tag.DeviceId,
                tag.SemanticRole,
                tag.Address,
                tag.DataType,
                tag.Protocol,
                tag.AdapterInstance,
                tag.ScanRateMs,
                tag.Deadband,
                tag.IsCalculated,
                tag.Expression,
                tag.Writable,
                tag.RawMin,
                tag.RawMax,
                tag.ScaledMin,
                tag.ScaledMax,
                CreatedAt = createdAt,
                UpdatedAt = updatedAt,
            };
        }

        return new
        {
            tag.TagId,
            tag.Name,
            tag.Description,
            tag.Unit,
            tag.Enabled,
            tag.AssetId,
            tag.DeviceId,
            tag.SemanticRole,
            tag.Address,
            tag.DataType,
            tag.Protocol,
            tag.AdapterInstance,
            tag.ScanRateMs,
            tag.Deadband,
            tag.IsCalculated,
            tag.Expression,
            tag.Writable,
            CreatedAt = createdAt,
            UpdatedAt = updatedAt,
        };
    }
}
