using System.Collections.Concurrent;
using System.Globalization;
using System.Net;
using Microsoft.AspNetCore.HttpOverrides;

namespace EdgeGateway.Host.Api;

/// <summary>
/// Sabit Pencere (Fixed Window) Rate Limiting Middleware.
/// /api/private/*, /api/admin/* ve /metrics rotalarına uygulanır. Kimlik
/// doğrulama denemeleri ayrı ve daha sıkı bir pencere kullanır; böylece genel
/// API kotasını yükseltmek kaba kuvvet korumasını yanlışlıkla gevşetmez.
/// Varsayılan: genel rotalarda IP başına dakikada 120 istek, login rotasında
/// IP başına dakikada 10 istek.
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
    private readonly LimitProfile _generalLimit;
    private readonly LimitProfile _loginLimit;
    private readonly PathString[] _limitedPaths;
    private readonly TimeProvider _timeProvider;
    private readonly ConcurrentDictionary<string, SlidingWindow> _counters = new();
    private long _lastCleanupTicks;

    private static readonly PathString LoginPath = new("/api/auth/login");
    private static readonly long CleanupIntervalTicks = TimeSpan.FromMinutes(10).Ticks;

    public RateLimitingMiddleware(
        RequestDelegate next,
        IConfiguration configuration,
        ILogger<RateLimitingMiddleware> logger,
        TimeProvider timeProvider)
    {
        _next = next;
        _logger = logger;
        _timeProvider = timeProvider;
        _lastCleanupTicks = _timeProvider.GetUtcNow().Ticks;

        var rateLimitSection = configuration.GetSection("RateLimit");
        _generalLimit = new LimitProfile(
            Math.Clamp(rateLimitSection.GetValue<int>("WindowSeconds", 60), 1, 3600),
            Math.Clamp(rateLimitSection.GetValue<int>("MaxRequestsPerWindow", 120), 1, 100_000));
        _loginLimit = new LimitProfile(
            Math.Clamp(rateLimitSection.GetValue<int>("LoginWindowSeconds", 60), 1, 3600),
            Math.Clamp(rateLimitSection.GetValue<int>("LoginMaxRequestsPerWindow", 10), 1, 10_000));

        _limitedPaths =
        [
            "/api/private",
            "/api/history",
            "/api/tags/export/history/raw",
            "/metrics",
            "/api/admin"
        ];
    }

    public async Task InvokeAsync(HttpContext context)
    {
        var path = context.Request.Path;
        var isLogin = path.Equals(LoginPath)
            || path.Equals(new PathString(LoginPath.Value + "/"));
        var requiresLimit = isLogin || _limitedPaths.Any(p => path.StartsWithSegments(p));

        if (!requiresLimit)
        {
            await _next(context);
            return;
        }

        var clientIp = context.Connection.RemoteIpAddress?.ToString() ?? "unknown";
        var profile = isLogin ? _loginLimit : _generalLimit;
        var bucket = isLogin ? "login" : "general";
        var counterKey = $"{bucket}:{clientIp}";
        var window = _counters.GetOrAdd(
            counterKey,
            _ => new SlidingWindow(profile.WindowSeconds, profile.MaxRequests, _timeProvider));

        if (!window.TryIncrement(out var firstRejection))
        {
            // Do not log credentials or request bodies. One concise event is enough
            // for an upstream alert while the response tells the client when to retry.
            if (firstRejection)
            {
                _logger.LogWarning(
                    "Rate limit exceeded. Bucket: {Bucket}, IP: {IP}, Path: {Path}",
                    bucket,
                    clientIp,
                    path);
            }
            context.Response.StatusCode = StatusCodes.Status429TooManyRequests;
            context.Response.ContentType = "application/json";
            context.Response.Headers.CacheControl = "no-store";
            context.Response.Headers.RetryAfter = window.RetryAfterSeconds
                .ToString(CultureInfo.InvariantCulture);
            await context.Response.WriteAsync(
                "{\"error\":\"Too many requests. Try again after the Retry-After interval.\"}");
            return;
        }

        CleanupExpiredCounters();

        await _next(context);
    }

    private void CleanupExpiredCounters()
    {
        var now = _timeProvider.GetUtcNow().Ticks;
        var previous = Interlocked.Read(ref _lastCleanupTicks);
        if (now - previous < CleanupIntervalTicks
            || Interlocked.CompareExchange(ref _lastCleanupTicks, now, previous) != previous)
        {
            return;
        }

        foreach (var item in _counters)
        {
            if (item.Value.IsExpired(now, CleanupIntervalTicks))
            {
                _counters.TryRemove(item.Key, out _);
            }
        }
    }

    private readonly record struct LimitProfile(int WindowSeconds, int MaxRequests);

    /// <summary>
    /// Basit kayan pencere (sliding window) rate limiter.
    /// Her pencere başlangıcında sayaç sıfırlanır.
    /// </summary>
    private sealed class SlidingWindow
    {
        private readonly int _windowSeconds;
        private readonly int _maxRequests;
        private readonly TimeProvider _timeProvider;
        private readonly object _gate = new();
        private int _counter;
        private long _windowStartTicks;
        private long _lastSeenTicks;

        private static readonly long _ticksPerSecond = TimeSpan.TicksPerSecond;

        public SlidingWindow(
            int windowSeconds,
            int maxRequests,
            TimeProvider timeProvider)
        {
            _windowSeconds = windowSeconds;
            _maxRequests = maxRequests;
            _timeProvider = timeProvider;
            _windowStartTicks = _timeProvider.GetUtcNow().Ticks;
            _lastSeenTicks = _windowStartTicks;
            _counter = 0;
        }

        public bool TryIncrement(out bool firstRejection)
        {
            lock (_gate)
            {
                var now = _timeProvider.GetUtcNow().Ticks;
                _lastSeenTicks = now;
                var elapsed = (now - _windowStartTicks) / _ticksPerSecond;

                if (elapsed >= _windowSeconds)
                {
                    // Reset and increment are one critical section. Without this,
                    // parallel callers at the boundary can repeatedly erase each
                    // other's increments and exceed the configured login quota.
                    _windowStartTicks = now;
                    _counter = 0;
                }

                _counter++;
                firstRejection = _counter == _maxRequests + 1;
                return _counter <= _maxRequests;
            }
        }

        public int RetryAfterSeconds
        {
            get
            {
                lock (_gate)
                {
                    var elapsedTicks = Math.Max(
                        0,
                        _timeProvider.GetUtcNow().Ticks - _windowStartTicks);
                    var remainingTicks = Math.Max(
                        TimeSpan.TicksPerSecond,
                        TimeSpan.FromSeconds(_windowSeconds).Ticks - elapsedTicks);
                    return Math.Max(1, (int)Math.Ceiling(
                        remainingTicks / (double)TimeSpan.TicksPerSecond));
                }
            }
        }

        public bool IsExpired(long nowTicks, long idleTicks)
        {
            lock (_gate)
            {
                return nowTicks - _lastSeenTicks >= idleTicks;
            }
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

/// <summary>
/// Configures a single, spoof-resistant forwarded-address hop. ASP.NET's
/// forwarded-header middleware ignores the header unless the immediate transport
/// peer appears in <c>ForwardedHeaders:KnownProxies</c>.
/// </summary>
public static class TrustedProxyForwarding
{
    public static void Configure(
        ForwardedHeadersOptions options,
        IConfiguration configuration)
    {
        ArgumentNullException.ThrowIfNull(options);
        ArgumentNullException.ThrowIfNull(configuration);

        options.ForwardedHeaders = ForwardedHeaders.XForwardedFor | ForwardedHeaders.XForwardedProto;
        options.ForwardLimit = 1;

        // Never inherit framework defaults or trust a subnet. Production pins
        // the HAProxy container to one address and lists only that address here.
        options.KnownNetworks.Clear();
        options.KnownProxies.Clear();

        var configured = configuration
            .GetSection("ForwardedHeaders:KnownProxies")
            .GetChildren()
            .Select(child => child.Value?.Trim())
            .Where(value => !string.IsNullOrWhiteSpace(value))
            .Select(value => value!)
            .ToArray();

        if (configured.Length == 0)
        {
            configured = (configuration["ForwardedHeaders:KnownProxies"] ?? string.Empty)
                .Split(',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries);
        }

        foreach (var rawAddress in configured.Distinct(StringComparer.Ordinal))
        {
            if (!IPAddress.TryParse(rawAddress, out var address)
                || address.Equals(IPAddress.Any)
                || address.Equals(IPAddress.IPv6Any))
            {
                throw new InvalidOperationException(
                    $"ForwardedHeaders:KnownProxies contains invalid exact IP address '{rawAddress}'.");
            }

            options.KnownProxies.Add(address);
        }
    }
}
