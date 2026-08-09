using System.Globalization;
using Dapper;
using EdgeGateway.Infrastructure.Sqlite;

namespace EdgeGateway.Host.Sbo;

/// <summary>
/// Periyodik olarak süresi dolmuş "Pending" SBO oturumlarını "Expired" durumuna geçiren
/// arka plan servisi. Varsayılan olarak her 10 saniyede bir çalışır.
/// </summary>
public sealed class SboExpiryService : BackgroundService
{
    private readonly ISqliteConnectionFactory _connectionFactory;
    private readonly ILogger<SboExpiryService> _logger;

    public SboExpiryService(ISqliteConnectionFactory connectionFactory, ILogger<SboExpiryService> logger)
    {
        _connectionFactory = connectionFactory;
        _logger = logger;
    }

    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        _logger.LogInformation("SBO expiry service started (interval: 10s)");

        while (!stoppingToken.IsCancellationRequested)
        {
            try
            {
                await Task.Delay(TimeSpan.FromSeconds(10), stoppingToken);

                var now = DateTimeOffset.UtcNow;
                using var connection = _connectionFactory.CreateConnection();

                var expired = await connection.ExecuteAsync(
                    """
                    UPDATE sbo_audit_log
                    SET state = 'Expired', failure_reason = 'SBO timeout expired'
                    WHERE state = 'Pending' AND expires_at <= @now;
                    """,
                    new { now = now.ToString("O", CultureInfo.InvariantCulture) });

                if (expired > 0)
                {
                    _logger.LogInformation("SBO expiry: {Count} stale pending sessions expired", expired);
                }
            }
            catch (OperationCanceledException) when (stoppingToken.IsCancellationRequested)
            {
                break;
            }
            catch (Exception ex)
            {
                _logger.LogError(ex, "SBO expiry service error");
            }
        }

        _logger.LogInformation("SBO expiry service stopped");
    }
}