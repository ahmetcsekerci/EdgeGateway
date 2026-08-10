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

    // Exponential backoff constants for SQLITE_BUSY / transient failures.
    private const int MaxRetryAttempts = 5;
    private static readonly TimeSpan InitialRetryDelay = TimeSpan.FromMilliseconds(50);
    private static readonly TimeSpan MaxRetryDelay = TimeSpan.FromSeconds(2);
    // 1.5 çarpan ile 50ms → 75ms → 112ms → 169ms → 253ms (~539ms toplam)
    private const double BackoffMultiplier = 1.5;

    public SqliteBatchWriter(ISqliteConnectionFactory connectionFactory, ILogger<SqliteBatchWriter> logger)
    {
        _connectionFactory = connectionFactory;
        _logger = logger;
    }

    /// <inheritdoc />
    public async Task WriteBatchAsync(IReadOnlyList<SensorRecord> records, CancellationToken ct = default)
    {
        if (records.Count == 0) return;

        for (int attempt = 0; attempt < MaxRetryAttempts; attempt++)
        {
            try
            {
                await WriteBatchInternalAsync(records, ct);
                return; // success
            }
            catch (Exception ex) when (IsTransientSqliteError(ex) && attempt < MaxRetryAttempts - 1)
            {
                var delay = TimeSpan.FromMilliseconds(
                    InitialRetryDelay.TotalMilliseconds * Math.Pow(BackoffMultiplier, attempt));
                if (delay > MaxRetryDelay) delay = MaxRetryDelay;

                _logger.LogWarning(ex,
                    "SqliteBatchWriter: SQLITE_BUSY — deneme {Attempt}/{MaxRetry}, {Delay}ms sonra tekrar deneniyor.",
                    attempt + 1, MaxRetryAttempts, (int)delay.TotalMilliseconds);

                await Task.Delay(delay, ct);
            }
            catch (Exception ex)
            {
                _logger.LogError(ex,
                    "SqliteBatchWriter: {Count} kayıt {Attempt} deneme sonunda başarısız oldu, vazgeçiliyor.",
                    records.Count, attempt + 1);
                throw;
            }
        }
    }

    /// <summary>
    /// Transaction içinde toplu INSERT işlemini gerçekleştirir, hata durumunda rollback yapar.
    /// </summary>
    private async Task WriteBatchInternalAsync(IReadOnlyList<SensorRecord> records, CancellationToken ct)
    {
        using var connection = _connectionFactory.CreateConnection();
        using var transaction = connection.BeginTransaction();

        try
        {
            for (int offset = 0; offset < records.Count; offset += MaxBatchSize)
            {
                ct.ThrowIfCancellationRequested();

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
            try { transaction.Rollback(); }
            catch { /* ikincil hata yutulur */ }

            throw;
        }
    }

    /// <summary>
    /// SQLite geçici hatalarını (BUSY, LOCKED) ve genel transient hataları tanır.
    /// </summary>
    private static bool IsTransientSqliteError(Exception ex)
    {
        var msg = ex.Message;
        return msg.Contains("SQLITE_BUSY", StringComparison.OrdinalIgnoreCase)
            || msg.Contains("database is locked", StringComparison.OrdinalIgnoreCase)
            || (ex.InnerException is not null
                && (ex.InnerException.Message.Contains("SQLITE_BUSY", StringComparison.OrdinalIgnoreCase)
                 || ex.InnerException.Message.Contains("database is locked", StringComparison.OrdinalIgnoreCase)));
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
            parameters.Add(timestampParam, record.Timestamp.ToUniversalTime().ToString("O", CultureInfo.InvariantCulture));
            parameters.Add(valueParam, record.Value);
            parameters.Add(qualityParam, (int)record.Quality);
            parameters.Add(createdAtParam, record.CreatedAt.ToUniversalTime().ToString("O", CultureInfo.InvariantCulture));

            valueClauses[i] = $"({tagIdParam}, {timestampParam}, {valueParam}, {qualityParam}, {createdAtParam})";
        }

        var sql = $"""
            INSERT INTO SensorData (TagId, Timestamp, Value, Quality, CreatedAt)
            VALUES {string.Join(", ", valueClauses)};
            """;

        return (sql, parameters);
    }
}
