using System.Net;
using EdgeGateway.Host.Api;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.HttpOverrides;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Options;
using Xunit;

namespace EdgeGateway.Core.Tests;

public sealed class RateLimitingMiddlewareTests
{
    [Fact]
    public async Task Login_UsesDedicatedStrictBucket()
    {
        var limiter = CreateLimiter(loginMax: 2, generalMax: 20);

        Assert.Equal(StatusCodes.Status200OK, await SendAsync(limiter, "/api/auth/login"));
        Assert.Equal(StatusCodes.Status200OK, await SendAsync(limiter, "/api/auth/login"));

        var context = await SendContextAsync(limiter, "/api/auth/login");
        Assert.Equal(StatusCodes.Status429TooManyRequests, context.Response.StatusCode);
        Assert.True(context.Response.Headers.ContainsKey("Retry-After"));
        Assert.Equal("no-store", context.Response.Headers.CacheControl.ToString());
    }

    [Fact]
    public async Task LoginBucket_DoesNotConsumeGeneralApiQuota()
    {
        var limiter = CreateLimiter(loginMax: 1, generalMax: 1);

        Assert.Equal(StatusCodes.Status200OK, await SendAsync(limiter, "/api/auth/login"));
        Assert.Equal(StatusCodes.Status429TooManyRequests, await SendAsync(limiter, "/api/auth/login"));

        Assert.Equal(StatusCodes.Status200OK, await SendAsync(limiter, "/api/admin/users"));
        Assert.Equal(StatusCodes.Status429TooManyRequests, await SendAsync(limiter, "/api/admin/users"));
    }

    [Fact]
    public async Task UnlistedRoute_IsNotRateLimited()
    {
        var limiter = CreateLimiter(loginMax: 1, generalMax: 1);

        for (var i = 0; i < 5; i++)
        {
            Assert.Equal(StatusCodes.Status200OK, await SendAsync(limiter, "/health/live"));
        }
    }

    [Theory]
    [InlineData("/api/history")]
    [InlineData("/api/history/trend")]
    [InlineData("/api/tags/export/history/raw")]
    public async Task HistorianRoutes_UseBoundedGeneralQuota(string path)
    {
        var limiter = CreateLimiter(loginMax: 20, generalMax: 1);

        Assert.Equal(StatusCodes.Status200OK, await SendAsync(limiter, path));
        Assert.Equal(StatusCodes.Status429TooManyRequests, await SendAsync(limiter, path));
    }

    [Fact]
    public async Task TrustedProxy_UsesForwardedClientAddressForIndependentLoginBuckets()
    {
        var limiter = CreateLimiter(loginMax: 1, generalMax: 20);
        var proxyAddress = IPAddress.Parse("172.31.237.10");
        var forwarding = CreateForwardingMiddleware(limiter, proxyAddress);

        Assert.Equal(
            StatusCodes.Status200OK,
            await SendForwardedAsync(forwarding, proxyAddress, "192.0.2.10"));
        Assert.Equal(
            StatusCodes.Status429TooManyRequests,
            await SendForwardedAsync(forwarding, proxyAddress, "192.0.2.10"));

        // A second real client receives an independent ten-per-minute bucket.
        Assert.Equal(
            StatusCodes.Status200OK,
            await SendForwardedAsync(forwarding, proxyAddress, "192.0.2.11"));
    }

    [Fact]
    public async Task UntrustedPeer_CannotRotateSpoofedForwardedAddresses()
    {
        var limiter = CreateLimiter(loginMax: 1, generalMax: 20);
        var trustedProxy = IPAddress.Parse("172.31.237.10");
        var maliciousPeer = IPAddress.Parse("203.0.113.20");
        var forwarding = CreateForwardingMiddleware(limiter, trustedProxy);

        Assert.Equal(
            StatusCodes.Status200OK,
            await SendForwardedAsync(forwarding, maliciousPeer, "192.0.2.10"));

        // The untrusted peer remains the limiter identity even when it changes
        // X-Forwarded-For, so the second attempt is rejected.
        Assert.Equal(
            StatusCodes.Status429TooManyRequests,
            await SendForwardedAsync(forwarding, maliciousPeer, "192.0.2.11"));
    }

    [Fact]
    public void TrustedProxyConfiguration_RejectsWildcardAndPinsOneHop()
    {
        var configuration = new ConfigurationBuilder()
            .AddInMemoryCollection(new Dictionary<string, string?>
            {
                ["ForwardedHeaders:KnownProxies"] = "172.31.237.10",
            })
            .Build();
        var options = new ForwardedHeadersOptions();

        TrustedProxyForwarding.Configure(options, configuration);

        Assert.Equal(ForwardedHeaders.XForwardedFor | ForwardedHeaders.XForwardedProto, options.ForwardedHeaders);
        Assert.Equal(1, options.ForwardLimit);
        Assert.Empty(options.KnownNetworks);
        Assert.Equal(IPAddress.Parse("172.31.237.10"), Assert.Single(options.KnownProxies));

        var wildcardConfiguration = new ConfigurationBuilder()
            .AddInMemoryCollection(new Dictionary<string, string?>
            {
                ["ForwardedHeaders:KnownProxies"] = "0.0.0.0",
            })
            .Build();

        Assert.Throws<InvalidOperationException>(() =>
            TrustedProxyForwarding.Configure(new ForwardedHeadersOptions(), wildcardConfiguration));
    }

    [Fact]
    public async Task LoginWindowBoundary_AtomicallyEnforcesQuotaUnderConcurrency()
    {
        var clock = new ManualTimeProvider(
            new DateTimeOffset(2026, 8, 10, 12, 0, 0, TimeSpan.Zero));
        const int quota = 5;
        var limiter = CreateLimiter(loginMax: quota, generalMax: 20, clock);

        // Fill the old window, then place every caller on the exact reset boundary.
        for (var i = 0; i < quota; i++)
        {
            Assert.Equal(StatusCodes.Status200OK, await SendAsync(limiter, "/api/auth/login"));
        }
        clock.Advance(TimeSpan.FromSeconds(60));

        var start = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var requests = Enumerable.Range(0, 100)
            .Select(async _ =>
            {
                await start.Task;
                return await SendAsync(limiter, "/api/auth/login");
            })
            .ToArray();

        start.SetResult();
        var statuses = await Task.WhenAll(requests);

        Assert.Equal(quota, statuses.Count(status => status == StatusCodes.Status200OK));
        Assert.Equal(100 - quota, statuses.Count(status => status == StatusCodes.Status429TooManyRequests));
    }

    private static RateLimitingMiddleware CreateLimiter(
        int loginMax,
        int generalMax,
        TimeProvider? timeProvider = null)
    {
        var configuration = new ConfigurationBuilder()
            .AddInMemoryCollection(new Dictionary<string, string?>
            {
                ["RateLimit:WindowSeconds"] = "60",
                ["RateLimit:MaxRequestsPerWindow"] = generalMax.ToString(),
                ["RateLimit:LoginWindowSeconds"] = "60",
                ["RateLimit:LoginMaxRequestsPerWindow"] = loginMax.ToString(),
            })
            .Build();

        return new RateLimitingMiddleware(
            context =>
            {
                context.Response.StatusCode = StatusCodes.Status200OK;
                return Task.CompletedTask;
            },
            configuration,
            NullLogger<RateLimitingMiddleware>.Instance,
            timeProvider ?? TimeProvider.System);
    }

    private static async Task<int> SendAsync(RateLimitingMiddleware limiter, string path) =>
        (await SendContextAsync(limiter, path)).Response.StatusCode;

    private static async Task<DefaultHttpContext> SendContextAsync(
        RateLimitingMiddleware limiter,
        string path)
    {
        var context = new DefaultHttpContext();
        context.Connection.RemoteIpAddress = IPAddress.Parse("192.0.2.10");
        context.Request.Method = HttpMethods.Post;
        context.Request.Path = path;
        context.Response.Body = new MemoryStream();

        await limiter.InvokeAsync(context);
        return context;
    }

    private static ForwardedHeadersMiddleware CreateForwardingMiddleware(
        RateLimitingMiddleware limiter,
        IPAddress trustedProxy)
    {
        var options = new ForwardedHeadersOptions
        {
            ForwardedHeaders = ForwardedHeaders.XForwardedFor,
            ForwardLimit = 1,
        };
        options.KnownNetworks.Clear();
        options.KnownProxies.Clear();
        options.KnownProxies.Add(trustedProxy);

        return new ForwardedHeadersMiddleware(
            limiter.InvokeAsync,
            NullLoggerFactory.Instance,
            Options.Create(options));
    }

    private static async Task<int> SendForwardedAsync(
        ForwardedHeadersMiddleware forwarding,
        IPAddress transportPeer,
        string forwardedFor)
    {
        var context = new DefaultHttpContext();
        context.Connection.RemoteIpAddress = transportPeer;
        context.Request.Method = HttpMethods.Post;
        context.Request.Path = "/api/auth/login";
        context.Request.Headers["X-Forwarded-For"] = forwardedFor;
        context.Response.Body = new MemoryStream();

        await forwarding.Invoke(context);
        return context.Response.StatusCode;
    }

    private sealed class ManualTimeProvider(DateTimeOffset initial) : TimeProvider
    {
        private long _utcTicks = initial.UtcTicks;

        public override DateTimeOffset GetUtcNow() =>
            new(Interlocked.Read(ref _utcTicks), TimeSpan.Zero);

        public void Advance(TimeSpan duration) =>
            Interlocked.Add(ref _utcTicks, duration.Ticks);
    }
}
