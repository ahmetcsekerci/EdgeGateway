using Dapper;
using EdgeGateway.Core.Abstractions;
using EdgeGateway.Core.Models;

namespace EdgeGateway.Infrastructure.Sqlite;

/// <summary>
/// SQLite üzerinde izleme sorgularını gerçekleştiren servis.
/// Son değerler, zaman serileri ve genel durum özeti bu servis üzerinden döner.
/// </summary>
public sealed class SqliteMonitoringService : IMonitoringService
{
    private readonly ISqliteConnectionFactory _connectionFactory;
    private readonly ITagRepository _tagRepository;
    private readonly ISyncStatusRepository _syncStatusRepository;

    public SqliteMonitoringService(
        ISqliteConnectionFactory connectionFactory,
        ITagRepository tagRepository,
        ISyncStatusRepository syncStatusRepository)
    {
        _connectionFactory = connectionFactory;
        _tagRepository = tagRepository;
        _syncStatusRepository = syncStatusRepository;
    }

    /// <inheritdoc />
    public async Task<IReadOnlyList<TagSnapshot>> GetLatestSnapshotsAsync(CancellationToken cancellationToken = default)
    {
        var tags = await _tagRepository.GetAllAsync(cancellationToken);

        using var connection = _connectionFactory.CreateConnection();

        // Her etiket için en son satırı (TagId + en büyük Id) alır.
        // Zaman damgaları TEXT saklandığı için AOT-güvenli string DTO ile okunur.
        var latestRows = await connection.QueryAsync<SensorRowDto>(
            """
            SELECT s.Id, s.TagId, s.Timestamp, s.Value, s.Quality, s.CreatedAt
            FROM SensorData s
            INNER JOIN (
                SELECT TagId, MAX(Id) AS MaxId
                FROM SensorData
                GROUP BY TagId
            ) m ON m.TagId = s.TagId AND m.MaxId = s.Id;
            """);

        var latestByTag = latestRows
            .Select(ToSensorRecord)
            .ToDictionary(r => r.TagId, r => r);

        var snapshots = new List<TagSnapshot>(tags.Count + latestByTag.Count);

        // Yapılandırılmış etiketler (veri olsun olmasın) her zaman listelenir.
        foreach (var tag in tags)
        {
            latestByTag.TryGetValue(tag.TagId, out var record);

            snapshots.Add(new TagSnapshot
            {
                Id = tag.Id,
                TagId = tag.TagId,
                Name = tag.Name,
                Unit = tag.Unit,
                Enabled = tag.Enabled,
                IsConfigured = true,
                Value = record?.Value,
                Timestamp = record?.Timestamp,
                Quality = record?.Quality ?? default,
            });
        }

        // Veri olan ama tanımsız (keşfedilmiş/izlenen) etiketler de listelenir.
        foreach (var (tagId, record) in latestByTag)
        {
            if (snapshots.Any(s => s.TagId == tagId))
            {
                continue;
            }

            snapshots.Add(new TagSnapshot
            {
                TagId = tagId,
                Name = tagId,
                IsConfigured = false,
                Enabled = true,
                Value = record.Value,
                Timestamp = record.Timestamp,
                Quality = record.Quality,
            });
        }

        return snapshots
            .OrderBy(s => s.TagId, StringComparer.Ordinal)
            .ToList();
    }

    /// <inheritdoc />
    public async Task<IReadOnlyList<DataPoint>> GetSeriesAsync(string tagId, int limit, CancellationToken cancellationToken = default)
    {
        using var connection = _connectionFactory.CreateConnection();

        var rows = await connection.QueryAsync<DataPointRowDto>(
            """
            SELECT Timestamp, Value
            FROM SensorData
            WHERE TagId = @TagId
            ORDER BY Id DESC
            LIMIT @Limit;
            """,
            new { TagId = tagId, Limit = Math.Max(1, Math.Min(limit, 10000)) });

        // Zaman sırasıyla döndür (grafikler için artan).
        return rows
            .Select(r => new DataPoint
            {
                Timestamp = SqliteTimestampParser.Parse(r.Timestamp),
                Value = r.Value,
            })
            .Reverse()
            .ToList();
    }

    /// <inheritdoc />
    public async Task<GatewayStatus> GetGatewayStatusAsync(CancellationToken cancellationToken = default)
    {
        using var connection = _connectionFactory.CreateConnection();

        var sensorDataCount = await connection.ExecuteScalarAsync<long>("SELECT COUNT(*) FROM SensorData;");
        var tags = await _tagRepository.GetAllAsync(cancellationToken);
        var syncStatus = await _syncStatusRepository.GetAsync("SensorData", cancellationToken);

        return new GatewayStatus
        {
            SensorDataCount = sensorDataCount,
            ConfiguredTags = tags.Count,
            EnabledTags = tags.Count(t => t.Enabled),
            PendingChannelItems = 0,
            ChannelCapacity = 0,
            DiskUsagePercent = 0,
            LastSyncAttempt = syncStatus?.LastSyncAttempt,
            LastSyncSuccess = syncStatus?.LastSyncSuccess ?? false,
        };
    }

    /// <summary>String DTO satırını <see cref="SensorRecord"/> modeline çevirir.</summary>
    private static SensorRecord ToSensorRecord(SensorRowDto row) => new()
    {
        Id = row.Id,
        TagId = row.TagId,
        Timestamp = SqliteTimestampParser.Parse(row.Timestamp),
        Value = row.Value,
        Quality = (Quality)row.Quality,
        CreatedAt = SqliteTimestampParser.Parse(row.CreatedAt),
    };
}
