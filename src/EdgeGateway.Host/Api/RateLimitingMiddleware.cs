using System.Collections.Concurrent;
using System.Threading.RateLimiting;

namespace EdgeGateway.Host.Api;

/// <summary>
/// Sabit Pencere (Fixed Window) Rate Limiting Middleware.
/// /api/private/* ve /metrics rotalarına uygulanır.
/// Varsayılan: IP başına dakikada 120 istek (2 req/sn).
/// Yapılandırma appsettings.json > "RateLimit" bölümünden okunur.
/// 
/// Edge cihazlarda düşük bellek ayak izi için 
/// <see cref="System.Threading.RateLimiting"/> yerine 
/// basit ConcurrentDictionary + SlidingWindow kullanır.
/// </summary>
public sealed class RateLimitingMiddleware
{
    private readonly RequestDelegate _next;
    private readonly ILogger<RateLimitingMiddleware> _logger;
    private readonly int _windowSeconds;
    private readonly int _maxRequestsPerWindow;
    private readonly PathString[] _limitedPaths;
    private readonly ConcurrentDictionary<string, SlidingWindow> _counters = new();

    public RateLimitingMiddleware(
        RequestDelegate next,
        IConfiguration configuration,
        ILogger<RateLimitingMiddleware> logger)
    {
        _next = next;
        _logger = logger;

        var rateLimitSection = configuration.GetSection("RateLimit");
        _windowSeconds = rateLimitSection.GetValue<int>("WindowSeconds", 60);
        _maxRequestsPerWindow = rateLimitSection.GetValue<int>("MaxRequestsPerWindow", 120);

        _limitedPaths =
        [
            "/api/private",
            "/metrics",
            "/api/admin"
        ];
    }

    public async Task InvokeAsync(HttpContext context)
    {
        var path = context.Request.Path;
        var requiresLimit = _limitedPaths.Any(p => path.StartsWithSegments(p));

        if (!requiresLimit)
        {
            await _next(context);
            return;
        }

        var clientIp = context.Connection.RemoteIpAddress?.ToString() ?? "unknown";
        var window = _counters.GetOrAdd(clientIp, _ => new SlidingWindow(_windowSeconds, _maxRequestsPerWindow));

        if (!window.TryIncrement())
        {
            _logger.LogWarning("Rate limit aşıldı. IP: {IP}, Path: {Path}", clientIp, path);
            context.Response.StatusCode = 429; // Too Many Requests
            context.Response.Headers.RetryAfter = _windowSeconds.ToString();
            await context.Response.WriteAsync(
                $"{{\"error\":\"Rate limit exceeded. Try again in {_windowSeconds} seconds.\"}}");
            return;
        }

        await _next(context);
    }

    /// <summary>
    /// Basit kayan pencere (sliding window) rate limiter.
    /// Her pencere başlangıcında sayaç sıfırlanır.
    /// </summary>
    private sealed class SlidingWindow
    {
        private readonly int _windowSeconds;
        private readonly int _maxRequests;
        private int _counter;
        private long _windowStartTicks;

        private static readonly long _ticksPerSecond = TimeSpan.TicksPerSecond;

        public SlidingWindow(int windowSeconds, int maxRequests)
        {
            _windowSeconds = windowSeconds;
            _maxRequests = maxRequests;
            _windowStartTicks = DateTimeOffset.UtcNow.Ticks;
            _counter = 0;
        }

        public bool TryIncrement()
        {
            var now = DateTimeOffset.UtcNow.Ticks;
            var elapsed = (now - Interlocked.Read(ref _windowStartTicks)) / _ticksPerSecond;

            if (elapsed >= _windowSeconds)
            {
                // Pencere süresi doldu → sıfırla
                Interlocked.Exchange(ref _windowStartTicks, now);
                Interlocked.Exchange(ref _counter, 0);
            }

            var current = Interlocked.Increment(ref _counter);
            return current <= _maxRequests;
        }
    }
}

/// <summary>
/// RateLimitingMiddleware için extension metodu.
/// </summary>
public static class RateLimitingMiddlewareExtensions
{
    public static IApplicationBuilder UseRateLimiting(this IApplicationBuilder builder)
    {
        return builder.UseMiddleware<RateLimitingMiddleware>();
    }
}