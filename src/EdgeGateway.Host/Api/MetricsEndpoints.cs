using EdgeGateway.Core.Abstractions;
using Prometheus;

namespace EdgeGateway.Host.Api;

/// <summary>
/// Prometheus /metrics endpoint'i.
/// Histogram, Counter ve Gauge metriklerini dışa aktarır.
/// <see cref="prometheus-net.AspNetCore"/> NuGet paketi kullanılır.
/// EdgeGateway.Host.csproj içinde zaten referanslıdır.
/// </summary>
public static class MetricsEndpoints
{
    // IIoT Gateway spesifik metrikleri
    private static readonly Counter TagIngestionTotal = Metrics.CreateCounter(
        "edge_gateway_tag_ingestion_total",
        "Toplam işlenen tag sayısı.");

    private static readonly Gauge TagIngestionRate = Metrics.CreateGauge(
        "edge_gateway_tag_ingestion_rate",
        "Saniyedeki tag işleme hızı.");

    private static readonly Histogram WriteLatencyMs = Metrics.CreateHistogram(
        "edge_gateway_write_latency_ms",
        "SQLite toplu yazma gecikmesi (ms).",
        new HistogramConfiguration
        {
            Buckets = new[] { 1.0, 5.0, 10.0, 25.0, 50.0, 100.0, 250.0, 500.0, 1000.0 }
        });

    private static readonly Gauge SqliteRecordCount = Metrics.CreateGauge(
        "edge_gateway_sqlite_record_count",
        "SQLite SensorData tablosundaki toplam kayıt sayısı.");

    private static readonly Gauge DiskUsagePercent = Metrics.CreateGauge(
        "edge_gateway_disk_usage_percent",
        "Data disk kullanım yüzdesi.");

    public static void MapMetricsEndpoints(this WebApplication app)
    {
        // Prometheus scrape endpoint
        app.UseMetricServer("/metrics");

        // Özel HTTP metrik yakalama
        app.UseHttpMetrics(options =>
        {
            options.RequestDuration.Histogram = Metrics.CreateHistogram(
                "edge_gateway_http_request_duration_ms",
                "HTTP istek süresi (ms).",
                new HistogramConfiguration
                {
                    Buckets = new[] { 1.0, 5.0, 10.0, 25.0, 50.0, 100.0, 250.0, 500.0, 1000.0, 5000.0 }
                });
        });

        // Metrik güncelleme endpoint'i (iç worker'lar tarafından çağrılır)
        app.MapPost("/api/metrics/report", (MetricReport report) =>
        {
            TagIngestionTotal.IncTo(report.TagIngestionTotal);
            TagIngestionRate.Set(report.TagIngestionRate);
            WriteLatencyMs.Observe(report.WriteLatencyMs);
            SqliteRecordCount.Set(report.SqliteRecordCount);
            DiskUsagePercent.Set(report.DiskUsagePercent);

            return Results.Ok(new { updated = DateTimeOffset.UtcNow });
        }).RequireAuthorization(); // JWT korumalı
    }
}

/// <summary>
/// İç metrik raporlama DTO'su.
/// </summary>
public sealed class MetricReport
{
    public long TagIngestionTotal { get; set; }
    public double TagIngestionRate { get; set; }
    public double WriteLatencyMs { get; set; }
    public long SqliteRecordCount { get; set; }
    public double DiskUsagePercent { get; set; }
}