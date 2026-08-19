using System.Diagnostics;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json.Serialization;
using EdgeGateway.Core.Abstractions;
using EdgeGateway.Core.Models;
using EdgeGateway.Infrastructure.Sqlite;
using Microsoft.Data.Sqlite;

namespace EdgeGateway.Host.Testing;

/// <summary>
/// Testing-environment-only capacity fixture. Data is generated deterministically, but
/// tag definitions and historian samples are persisted through the same repository/batch
/// writer implementations used by the product. It deliberately does not simulate
/// protocol wire throughput; that remains a separate field/load qualification concern.
/// </summary>
internal sealed class CapacityTestData(
    StabilityTestData stability,
    ITagRepository tags,
    ISqliteBatchWriter historian,
    ISqliteConnectionFactory connections)
{
    private static readonly HashSet<int> SupportedTiers = [5_000, 20_000, 50_000];
    private const int BatchSize = 1_000;
    private const int SamplesPerTag = 2;

    public static bool IsSupportedTier(int tagCount) => SupportedTiers.Contains(tagCount);

    public async Task<CapacityFixtureResult> PrepareAsync(int tagCount, CancellationToken ct = default)
    {
        if (!IsSupportedTier(tagCount))
            throw new ArgumentOutOfRangeException(nameof(tagCount), "Capacity tier must be one of 5000, 20000, or 50000 tags.");

        await stability.ResetAsync(ct);
        await RemoveStabilityBulkAsync(ct);

        var now = DateTimeOffset.UtcNow;
        var tagSeed = Stopwatch.StartNew();
        for (var offset = 1; offset < tagCount; offset += BatchSize)
        {
            ct.ThrowIfCancellationRequested();
            var take = Math.Min(BatchSize, tagCount - offset);
            var batch = new List<TagDefinition>(take);
            for (var index = 0; index < take; index++)
            {
                var number = offset + index;
                batch.Add(new TagDefinition
                {
                    TagId = $"capacity-{number:D6}",
                    Name = $"Capacity Tag {number:D6}",
                    Description = $"RC1 deterministic {tagCount}-tag capacity fixture",
                    Unit = "unit",
                    Enabled = false,
                    Address = (50_000 + number).ToString(System.Globalization.CultureInfo.InvariantCulture),
                    DataType = "float",
                    Protocol = "ModbusTcp",
                    AdapterInstance = "stability-adapter",
                    ScanRateMs = 1_000,
                    Deadband = 0,
                    AssetId = "stability-line",
                    DeviceId = "stability-device",
                    CanonicalPath = $"Plant/Packaging/Capacity/{number:D6}",
                    SemanticRole = "Measurement",
                    ScanClassId = "normal",
                    HistorianPolicyId = "always",
                    CreatedAt = now,
                    UpdatedAt = now,
                });
            }

            await tags.BulkUpsertAsync(batch, ct);
        }
        tagSeed.Stop();

        var historianSeed = Stopwatch.StartNew();
        long expectedHistorianRows = 0;
        for (var offset = 0; offset < tagCount; offset += BatchSize)
        {
            ct.ThrowIfCancellationRequested();
            var take = Math.Min(BatchSize, tagCount - offset);
            var records = new List<SensorRecord>(take * SamplesPerTag);
            for (var index = 0; index < take; index++)
            {
                var number = offset + index;
                var tagId = number == 0 ? "stability-temperature" : $"capacity-{number:D6}";
                for (var sample = 0; sample < SamplesPerTag; sample++)
                {
                    records.Add(new SensorRecord
                    {
                        TagId = tagId,
                        Timestamp = now.AddSeconds(-SamplesPerTag + sample),
                        Value = number + sample / 10d,
                        Quality = Quality.Good,
                        CreatedAt = now,
                    });
                }
            }

            await historian.WriteBatchAsync(records, ct);
            expectedHistorianRows += records.Count;
        }
        historianSeed.Stop();

        var readback = Stopwatch.StartNew();
        var allTags = await tags.GetAllAsync(ct);
        readback.Stop();
        if (allTags.Count != tagCount)
            throw new InvalidOperationException($"Capacity fixture expected {tagCount} tags but repository returned {allTags.Count}.");

        var (databaseBytes, sensorRows) = await MeasureDatabaseAsync(ct);
        if (sensorRows != expectedHistorianRows)
            throw new InvalidOperationException($"Capacity fixture expected {expectedHistorianRows} historian rows but database contains {sensorRows}.");

        return new CapacityFixtureResult
        {
            RequestedTagCount = tagCount,
            PersistedTagCount = allTags.Count,
            PersistedHistorianRows = sensorRows,
            TagSeedMilliseconds = tagSeed.ElapsedMilliseconds,
            HistorianSeedMilliseconds = historianSeed.ElapsedMilliseconds,
            ReadAllTagsMilliseconds = readback.ElapsedMilliseconds,
            DatabaseBytes = databaseBytes,
            WorkingSetBytes = Process.GetCurrentProcess().WorkingSet64,
            BatchSize = BatchSize,
            SamplesPerTag = SamplesPerTag,
        };
    }

    private async Task RemoveStabilityBulkAsync(CancellationToken ct)
    {
        await using var connection = connections.CreateConnection();
        await using var transaction = (SqliteTransaction)await connection.BeginTransactionAsync(ct);
        await using var sensorDelete = connection.CreateCommand();
        sensorDelete.Transaction = transaction;
        sensorDelete.CommandText = "DELETE FROM SensorData;";
        await sensorDelete.ExecuteNonQueryAsync(ct);

        await using var tagDelete = connection.CreateCommand();
        tagDelete.Transaction = transaction;
        tagDelete.CommandText = "DELETE FROM Tags WHERE TagId <> 'stability-temperature';";
        await tagDelete.ExecuteNonQueryAsync(ct);
        await transaction.CommitAsync(ct);
    }

    private async Task<(long DatabaseBytes, long SensorRows)> MeasureDatabaseAsync(CancellationToken ct)
    {
        await using var connection = connections.CreateConnection();
        long pageCount;
        long pageSize;
        await using (var pageCountCommand = connection.CreateCommand())
        {
            pageCountCommand.CommandText = "PRAGMA page_count;";
            pageCount = Convert.ToInt64(await pageCountCommand.ExecuteScalarAsync(ct), System.Globalization.CultureInfo.InvariantCulture);
        }
        await using (var pageSizeCommand = connection.CreateCommand())
        {
            pageSizeCommand.CommandText = "PRAGMA page_size;";
            pageSize = Convert.ToInt64(await pageSizeCommand.ExecuteScalarAsync(ct), System.Globalization.CultureInfo.InvariantCulture);
        }
        await using var sensorCommand = connection.CreateCommand();
        sensorCommand.CommandText = "SELECT COUNT(*) FROM SensorData;";
        var sensorRows = Convert.ToInt64(await sensorCommand.ExecuteScalarAsync(ct), System.Globalization.CultureInfo.InvariantCulture);
        return (checked(pageCount * pageSize), sensorRows);
    }
}

public sealed class CapacityFixtureResult
{
    public int RequestedTagCount { get; set; }
    public int PersistedTagCount { get; set; }
    public long PersistedHistorianRows { get; set; }
    public long TagSeedMilliseconds { get; set; }
    public long HistorianSeedMilliseconds { get; set; }
    public long ReadAllTagsMilliseconds { get; set; }
    public long DatabaseBytes { get; set; }
    public long WorkingSetBytes { get; set; }
    public int BatchSize { get; set; }
    public int SamplesPerTag { get; set; }
}

public static class CapacityTestingEndpoints
{
    public static void MapCapacityTestingApi(this WebApplication app)
    {
        if (!app.Environment.IsEnvironment("Testing") ||
            !app.Configuration.GetValue<bool>("StabilityTesting:Enabled"))
            return;

        var configuredSecret = app.Configuration["StabilityTesting:Secret"];
        if (string.IsNullOrWhiteSpace(configuredSecret))
            throw new InvalidOperationException("StabilityTesting:Secret is required for the capacity fixture.");

        app.MapPost("/__testing/capacity/{tagCount:int}", async (
            HttpContext context,
            CapacityTestData data,
            int tagCount,
            CancellationToken ct) =>
        {
            var supplied = Encoding.UTF8.GetBytes(context.Request.Headers["X-Stability-Secret"].ToString());
            var expected = Encoding.UTF8.GetBytes(configuredSecret);
            if (!CryptographicOperations.FixedTimeEquals(supplied, expected))
                return Results.NotFound();
            if (!CapacityTestData.IsSupportedTier(tagCount))
                return Results.BadRequest("Capacity tier must be one of 5000, 20000, or 50000 tags.");

            return Results.Ok(await data.PrepareAsync(tagCount, ct));
        });
    }
}

[JsonSourceGenerationOptions(PropertyNamingPolicy = JsonKnownNamingPolicy.CamelCase)]
[JsonSerializable(typeof(CapacityFixtureResult))]
internal sealed partial class CapacityTestingJsonContext : JsonSerializerContext;
