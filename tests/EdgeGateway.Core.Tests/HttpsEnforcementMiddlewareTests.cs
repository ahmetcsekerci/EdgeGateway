using EdgeGateway.Host.Api;
using Microsoft.AspNetCore.Http;
using Microsoft.Extensions.Configuration;

namespace EdgeGateway.Core.Tests;

public sealed class HttpsEnforcementMiddlewareTests
{
    [Fact]
    public async Task Required_https_rejects_plaintext_management_traffic()
    {
        var invoked = false;
        var middleware = Middleware(_ => { invoked = true; return Task.CompletedTask; }, required: true);
        var context = new DefaultHttpContext();
        context.Request.Path = "/api/tags";
        context.Response.Body = new MemoryStream();

        await middleware.InvokeAsync(context);

        Assert.Equal(StatusCodes.Status426UpgradeRequired, context.Response.StatusCode);
        Assert.False(invoked);
        Assert.Equal("TLS/1.2, HTTP/1.1", context.Response.Headers.Upgrade);
    }

    [Fact]
    public async Task Verified_https_and_internal_health_probes_continue()
    {
        var calls = 0;
        var middleware = Middleware(_ => { calls++; return Task.CompletedTask; }, required: true);
        var secure = new DefaultHttpContext();
        secure.Request.Scheme = "https";
        secure.Request.Path = "/api/tags";
        await middleware.InvokeAsync(secure);
        var health = new DefaultHttpContext();
        health.Request.Path = "/health/ready";
        await middleware.InvokeAsync(health);
        Assert.Equal(2, calls);
    }

    private static HttpsEnforcementMiddleware Middleware(RequestDelegate next, bool required)
    {
        var configuration = new ConfigurationBuilder().AddInMemoryCollection(
            new Dictionary<string, string?> { ["Ingress:RequireHttps"] = required.ToString() }).Build();
        return new HttpsEnforcementMiddleware(next, configuration);
    }
}
