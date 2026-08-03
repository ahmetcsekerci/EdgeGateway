using System.Globalization;
using Dapper;
using EdgeGateway.Core.Abstractions;
using EdgeGateway.Core.Models;
using Microsoft.Extensions.Logging;

[module: DapperAot]

namespace EdgeGateway.Infrastructure.Sqlite;

/// <summary>
/// Toplu kayıtları tek bir transaction ve tek bir çok-satırlı INSERT komutuyla
/// <c>SensorData</c> tablosuna yazan yazıcı. Döngü başına tek INSERT yerine
/// SQLite'ın çok-satırlı VALUES sözdizimini kullanarak komut başına tüm kayıtları
/// yazar — round-trip sayısını N'den 1'e düşürür (Native AOT uyumlu).
/// </summary>
public sealed class SqliteBatchWriter : ISqliteBatchWriter
{
    private const int MaxBatchSize = 500;

    private readonly ISqliteConnectionFactory _connectionFactory;
    private readonly ILogger<SqliteBatchWriter> _logger;

    public SqliteBatchWriter(ISqliteConnectionFactory connectionFactory, ILogger<SqliteBatchWriter> logger)
    {
        _connectionFactory = connectionFactory;
        _logger = logger;
    }

    /// <inheritdoc />
    public async Task WriteBatchAsync(IReadOnlyList<SensorRecord> records, CancellationToken cancellationToken = default)
    {
        if (records.Count == 0)
        {
            return;
        }

        using var connection = _connectionFactory.CreateConnection();
        using var transaction = connection.BeginTransaction();

        try
        {
            for (int offset = 0; offset < records.Count; offset += MaxBatchSize)
            {
                cancellationToken.ThrowIfCancellationRequested();

                var slice = records.Count - offset < MaxBatchSize
                    ? records.Count - offset
                    : MaxBatchSize;

                var (sql, parameters) = BuildMultiInsert(records, offset, slice);
                await connection.ExecuteAsync(sql, parameters, transaction);
            }

            transaction.Commit();
            _logger.LogDebug(
                "SqliteBatchWriter: {Count} kayıt {Chunks} komut ile yazıldı.",
                records.Count,
                (records.Count + MaxBatchSize - 1) / MaxBatchSize);
        }
        catch
        {
            try
            {
                transaction.Rollback();
            }
            catch
            {
                // Rollback hatası ikincil durumdur; asıl hatayı yutmayız.
            }

            _logger.LogError(
                "SqliteBatchWriter: {Count} kayıt yazılırken hata oluştu; transaction geri alındı.",
                records.Count);
            throw;
        }
    }

    /// <summary>
    /// Seçili aralıktaki kayıtlar için çok-satırlı INSERT komutu ve numaralı
    /// <see cref="DynamicParameters"/> üretir. Native AOT ile uyumludur.
    /// </summary>
    private static (string Sql, DynamicParameters Parameters) BuildMultiInsert(
        IReadOnlyList<SensorRecord> records,
        int offset,
        int count)
    {
        var parameters = new DynamicParameters();
        var valueClauses = new string[count];

        for (int i = 0; i < count; i++)
        {
            var record = records[offset + i];

            var tagIdParam = $"@TagId{i}";
            var timestampParam = $"@Timestamp{i}";
            var valueParam = $"@Value{i}";
            var qualityParam = $"@Quality{i}";
            var createdAtParam = $"@CreatedAt{i}";

            parameters.Add(tagIdParam, record.TagId);
            parameters.Add(timestampParam, record.Timestamp.ToString("O", CultureInfo.InvariantCulture));
            parameters.Add(valueParam, record.Value);
            parameters.Add(qualityParam, (int)record.Quality);
            parameters.Add(createdAtParam, record.CreatedAt.ToString("O", CultureInfo.InvariantCulture));

            valueClauses[i] = $"({tagIdParam}, {timestampParam}, {valueParam}, {qualityParam}, {createdAtParam})";
        }

        var sql = $"""
            INSERT INTO SensorData (TagId, Timestamp, Value, Quality, CreatedAt)
            VALUES {string.Join(", ", valueClauses)};
            """;

        return (sql, parameters);
    }
}
