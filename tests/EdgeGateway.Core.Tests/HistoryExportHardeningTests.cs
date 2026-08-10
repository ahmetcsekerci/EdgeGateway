using System.Text;
using EdgeGateway.Host.Scada;
using EdgeGateway.Infrastructure.Sqlite;
using Microsoft.Data.Sqlite;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Options;
using Xunit;

namespace EdgeGateway.Core.Tests;

public sealed class HistoryExportHardeningTests : IDisposable
{
    private readonly string _directory;
    private readonly SqliteConnectionFactory _factory;
    private readonly HistoryQueryService _service;

    public HistoryExportHardeningTests()
    {
        _directory = Path.Combine(
            Path.GetTempPath(),
            "edgegateway-history-export",
            Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(_directory);
        _factory = new SqliteConnectionFactory(
            Options.Create(new SqliteOptions
            {
                ConnectionString = $"Data Source={Path.Combine(_directory, "history.db")}",
            }),
            NullLogger<SqliteConnectionFactory>.Instance);
        _service = new HistoryQueryService(
            _factory,
            NullLogger<HistoryQueryService>.Instance);

        using var connection = _factory.CreateConnection();
        using var command = connection.CreateCommand();
        command.CommandText = """
            CREATE TABLE SensorData (
                Id INTEGER PRIMARY KEY AUTOINCREMENT,
                TagId TEXT NOT NULL,
                Timestamp TEXT NOT NULL,
                Value REAL NOT NULL,
                Quality TEXT NULL
            );
            CREATE INDEX IX_SensorData_TagId_Timestamp
                ON SensorData(TagId, Timestamp);
            """;
        command.ExecuteNonQuery();
    }

    [Fact]
    public async Task StreamExport_DeduplicatesTagsAndWritesCsvWithoutWholeResultBuffering()
    {
        var from = DateTimeOffset.Parse("2026-08-10T10:00:00Z");
        var to = from.AddHours(1);
        Insert("line,one", from.AddMinutes(1), 1.5, "Good");
        Insert("line,one", from.AddMinutes(2), 2.5, "Good");
        Insert("line-two", from.AddMinutes(3), 3.5, "Bad");
        Insert("outside", from.AddMinutes(4), 99, "Good");

        var tags = new[] { "line,one", "line-two", "line,one" };
        Assert.Equal(3, await _service.CountRawHistoryRowsAsync(tags, from, to));

        await using var output = new MemoryStream();
        await _service.WriteRawHistoryCsvAsync(output, tags, from, to);
        var csv = Encoding.UTF8.GetString(output.ToArray()).TrimStart('\uFEFF');
        var lines = csv.Split('\n', StringSplitOptions.RemoveEmptyEntries);

        Assert.Equal(4, lines.Length);
        Assert.Equal("TagId,Timestamp,Value,Quality", lines[0].TrimEnd('\r'));
        Assert.StartsWith("\"line,one\",", lines[1], StringComparison.Ordinal);
        Assert.StartsWith("\"line,one\",", lines[2], StringComparison.Ordinal);
        Assert.StartsWith("line-two,", lines[3], StringComparison.Ordinal);
        Assert.DoesNotContain("outside", csv, StringComparison.Ordinal);
    }

    [Fact]
    public async Task CountProbe_StopsAtOnePastGlobalRowLimit()
    {
        var from = DateTimeOffset.Parse("2026-08-10T10:00:00Z");
        var to = from.AddHours(1);
        using (var connection = _factory.CreateConnection())
        using (var command = connection.CreateCommand())
        {
            command.CommandText = """
                WITH RECURSIVE rows(value) AS (
                    VALUES(1)
                    UNION ALL
                    SELECT value + 1 FROM rows WHERE value < @Rows
                )
                INSERT INTO SensorData(TagId, Timestamp, Value, Quality)
                SELECT 'dense', @Timestamp, value, 'Good' FROM rows;
                """;
            command.Parameters.AddWithValue("@Rows", HistoryQueryService.MaxExportRows + 500);
            command.Parameters.AddWithValue("@Timestamp", from.AddMinutes(1).ToString("O"));
            await command.ExecuteNonQueryAsync();
        }

        var count = await _service.CountRawHistoryRowsAsync(
            new[] { "dense" }, from, to);

        Assert.Equal(HistoryQueryService.MaxExportRows + 1, count);
    }

    [Fact]
    public async Task ExportRequest_RejectsExcessiveTagAndTimeBounds()
    {
        var from = DateTimeOffset.UtcNow.AddHours(-1);
        var tooManyTags = Enumerable.Range(0, HistoryQueryService.MaxExportTags + 1)
            .Select(index => $"tag-{index}")
            .ToArray();

        await Assert.ThrowsAsync<ArgumentOutOfRangeException>(() =>
            _service.CountRawHistoryRowsAsync(tooManyTags, from, from.AddHours(1)));
        await Assert.ThrowsAsync<ArgumentOutOfRangeException>(() =>
            _service.CountRawHistoryRowsAsync(
                new[] { "tag" }, from, from.Add(HistoryQueryService.MaxExportWindow).AddMinutes(1)));
    }

    private void Insert(string tagId, DateTimeOffset timestamp, double value, string quality)
    {
        using var connection = _factory.CreateConnection();
        using var command = connection.CreateCommand();
        command.CommandText = """
            INSERT INTO SensorData(TagId, Timestamp, Value, Quality)
            VALUES (@TagId, @Timestamp, @Value, @Quality);
            """;
        command.Parameters.AddWithValue("@TagId", tagId);
        command.Parameters.AddWithValue("@Timestamp", timestamp.ToUniversalTime().ToString("O"));
        command.Parameters.AddWithValue("@Value", value);
        command.Parameters.AddWithValue("@Quality", quality);
        command.ExecuteNonQuery();
    }

    public void Dispose()
    {
        SqliteConnection.ClearAllPools();
        if (Directory.Exists(_directory))
        {
            Directory.Delete(_directory, recursive: true);
        }
    }
}
