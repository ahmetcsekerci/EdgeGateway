using EdgeGateway.Core.Abstractions;
using EdgeGateway.Host.Adapters;
using EdgeGateway.Host.Workers;
using Microsoft.Extensions.DependencyInjection;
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

    // --- Alım kanalı (backpressure) & adaptör sağlığı: scrape anında toplanır ---
    private static readonly Gauge ChannelDepth = Metrics.CreateGauge(
        "edge_gateway_channel_depth",
        "Alım kanalında bekleyen (tamponlanan) öğe sayısı.");

    private static readonly Gauge ChannelCapacity = Metrics.CreateGauge(
        "edge_gateway_channel_capacity",
        "Alım kanalı kapasitesi.");

    private static readonly Gauge AdapterHealthy = Metrics.CreateGauge(
        "edge_gateway_adapter_healthy",
        "Adaptör sağlıklı mı? (1=Healthy, 0=değil).",
        new GaugeConfiguration { LabelNames = new[] { "adapter", "type" } });

    private static readonly Gauge AdapterReads = Metrics.CreateGauge(
        "edge_gateway_adapter_reads_total",
        "Adaptör okuma sayacı (result=ok|fail).",
        new GaugeConfiguration { LabelNames = new[] { "adapter", "result" } });

    public static void MapMetricsEndpoints(this WebApplication app)
    {
        // Kanal derinliği ve adaptör sağlığı, /metrics her kazındığında (scrape) canlı
        // olarak okunur — böylece push beklemeden gerçek zamanlı gözlemlenir.
        var ingestion = app.Services.GetService<IngestionWorker>();
        var registry = app.Services.GetService<ProtocolAdapterRegistry>();
        Metrics.DefaultRegistry.AddBeforeCollectCallback(() =>
        {
            try
            {
                if (ingestion is not null)
                {
                    ChannelDepth.Set(ingestion.PendingCount);
                    ChannelCapacity.Set(ingestion.Capacity);
                }
                if (registry is not null)
                {
                    foreach (var entry in registry.GetAll())
                    {
                        var a = entry.Adapter;
                        AdapterHealthy.WithLabels(a.InstanceName, a.AdapterType)
                            .Set(a.Health == AdapterHealth.Healthy ? 1 : 0);
                        AdapterReads.WithLabels(a.InstanceName, "ok").Set(a.SuccessfulReadCount);
                        AdapterReads.WithLabels(a.InstanceName, "fail").Set(a.FailedReadCount);
                    }
                }
            }
            catch
            {
                // Metrik toplama ASLA scrape'i bozmamalı.
            }
        });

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