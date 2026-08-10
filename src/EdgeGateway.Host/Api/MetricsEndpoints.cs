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

    private static readonly Gauge ActiveAlarms = Metrics.CreateGauge(
        "edge_gateway_active_alarms",
        "Rafa kaldırılmamış aktif alarm sayısı.");

    private static readonly Gauge ProcessCpuPercent = Metrics.CreateGauge(
        "edge_gateway_process_cpu_usage_percent",
        "Ağ geçidi sürecinin tüm çekirdeklere normalize CPU kullanımı.");

    private static readonly Gauge ProcessWorkingSetBytes = Metrics.CreateGauge(
        "edge_gateway_process_working_set_bytes",
        "Ağ geçidi sürecinin fiziksel çalışma kümesi (bayt).");

    private static readonly Gauge ManagedMemoryBytes = Metrics.CreateGauge(
        "edge_gateway_managed_memory_bytes",
        ".NET yönetilen yığın boyutu (bayt).");

    private static readonly Gauge SignalRClients = Metrics.CreateGauge(
        "edge_gateway_signalr_clients",
        "Aktif SignalR istemci bağlantısı sayısı.");

    private static readonly Gauge DatabaseFileBytes = Metrics.CreateGauge(
        "edge_gateway_database_file_bytes",
        "SQLite ana/WAL/SHM dosya boyutu (bayt).",
        new GaugeConfiguration { LabelNames = new[] { "component" } });

    private static readonly Gauge HaLeader = Metrics.CreateGauge(
        "edge_gateway_ha_is_leader",
        "Bu örnek alarm/rapor işleme lideri mi? (1=aktif, 0=pasif).",
        new GaugeConfiguration { LabelNames = new[] { "instance" } });

    private static readonly Gauge DiagnosticsDatabaseQueryHealthy = Metrics.CreateGauge(
        "edge_gateway_diagnostics_database_query_healthy",
        "Tanılama alarm/satır sorgusunun son çalışması başarılı mı? (1=evet, 0=hayır).");

    private static readonly Gauge DiagnosticsDatabaseQueryAgeSeconds = Metrics.CreateGauge(
        "edge_gateway_diagnostics_database_query_age_seconds",
        "Tanılama veritabanı sayımlarının son başarılı yenilenmesinden beri geçen saniye.");

    public static void MapMetricsEndpoints(this WebApplication app)
    {
        // Kanal derinliği ve adaptör sağlığı, /metrics her kazındığında (scrape) canlı
        // olarak okunur — böylece push beklemeden gerçek zamanlı gözlemlenir.
        var ingestion = app.Services.GetService<IngestionWorker>();
        var registry = app.Services.GetService<ProtocolAdapterRegistry>();
        var diagnostics = app.Services.GetService<DiagnosticsService>();
        Metrics.DefaultRegistry.AddBeforeCollectCallback(() =>
        {
            try
            {
                if (ingestion is not null)
                {
                    ChannelDepth.Set(ingestion.PendingCount);
                    ChannelCapacity.Set(ingestion.Capacity);
                    TagIngestionTotal.IncTo(ingestion.TotalProcessed);
                    TagIngestionRate.Set(ingestion.IngestRatePerSecond);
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

                if (diagnostics is not null)
                {
                    var snapshot = diagnostics.Capture();
                    ActiveAlarms.Set(snapshot.ActiveAlarmCount);
                    ProcessCpuPercent.Set(snapshot.Process.CpuUsagePercent);
                    ProcessWorkingSetBytes.Set(snapshot.Process.WorkingSetBytes);
                    ManagedMemoryBytes.Set(snapshot.Process.ManagedMemoryBytes);
                    SignalRClients.Set(snapshot.SignalR.ActiveClients);
                    SqliteRecordCount.Set(snapshot.Database.SensorDataRows);
                    DatabaseFileBytes.WithLabels("main").Set(snapshot.Database.MainFileBytes);
                    DatabaseFileBytes.WithLabels("wal").Set(snapshot.Database.WalFileBytes);
                    DatabaseFileBytes.WithLabels("shm").Set(snapshot.Database.SharedMemoryFileBytes);
                    DatabaseFileBytes.WithLabels("total").Set(snapshot.Database.TotalFileBytes);
                    HaLeader.WithLabels(snapshot.HighAvailability.InstanceId)
                        .Set(snapshot.HighAvailability.IsLeader ? 1 : 0);
                    DiagnosticsDatabaseQueryHealthy.Set(snapshot.Database.CountQueryHealthy ? 1 : 0);
                    DiagnosticsDatabaseQueryAgeSeconds.Set(
                        snapshot.Database.LastSuccessfulCountQueryUtc is { } success
                            ? Math.Max(0, (DateTimeOffset.UtcNow - success).TotalSeconds)
                            : -1);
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
                "edge_gateway_http_request_duration_seconds",
                "HTTP istek süresi (saniye).",
                new HistogramConfiguration
                {
                    Buckets = new[] { 0.001, 0.005, 0.01, 0.025, 0.05, 0.1, 0.25, 0.5, 1.0, 5.0 }
                });
        });

        // Metrik güncelleme endpoint'i (iç worker'lar tarafından çağrılır)
        app.MapPost("/api/metrics/report", (MetricReport report) =>
        {
            if (report.TagIngestionTotal < 0
                || report.SqliteRecordCount < 0
                || !double.IsFinite(report.TagIngestionRate) || report.TagIngestionRate < 0
                || !double.IsFinite(report.WriteLatencyMs) || report.WriteLatencyMs < 0
                || !double.IsFinite(report.DiskUsagePercent)
                || report.DiskUsagePercent is < 0 or > 100)
            {
                return Results.BadRequest(new ErrorResponse
                {
                    Error = "Metric values must be finite and within their non-negative operational ranges.",
                });
            }

            TagIngestionTotal.IncTo(report.TagIngestionTotal);
            TagIngestionRate.Set(report.TagIngestionRate);
            WriteLatencyMs.Observe(report.WriteLatencyMs);
            SqliteRecordCount.Set(report.SqliteRecordCount);
            DiskUsagePercent.Set(report.DiskUsagePercent);

            return Results.Ok(new { updated = DateTimeOffset.UtcNow });
        }).RequireAuthorization(RbacPolicies.RequireAdmin);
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
