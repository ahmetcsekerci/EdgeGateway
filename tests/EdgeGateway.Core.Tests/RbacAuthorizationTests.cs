using System.IdentityModel.Tokens.Jwt;
using System.Security.Claims;
using System.Text;
using EdgeGateway.Host.Api;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Http;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Logging.Abstractions;

#pragma warning disable CS0618 // These tests intentionally exercise the quarantined legacy middleware contract.
using Microsoft.IdentityModel.Tokens;
using Xunit;

namespace EdgeGateway.Core.Tests;

/// <summary>
/// <see cref="JwtAuthMiddleware"/> için RBAC uygulama testleri. Middleware'i
/// gerçek bir <see cref="DefaultHttpContext"/> üzerinde çalıştırarak yetki
/// kararlarını doğrular:
///   • Eksik token          → 401 (sonraki middleware ÇAĞRILMAZ)
///   • Yetersiz rol          → 403 (sonraki middleware ÇAĞRILMAZ)
///   • Yeterli rol           → geçiş (sonraki middleware çağrılır)
///   • /api/auth/login dışındaki API okumaları en az Viewer gerektirir
///
/// Kapsanan granüler kurallar:
///   POST /api/tags/{id}/write   → Operator
///   POST /api/layouts           → Admin
///   GET|PUT /api/config[...]    → Supervisor
///   Alarm ACK                   → Operator
///   Alarm rule / SMTP           → Supervisor
///   /api/admin[...]             → Admin
///   Sınıflandırılmamış okuma    → Viewer (secure default)
///   Sınıflandırılmamış mutasyon → Supervisor (secure default)
/// </summary>
public sealed class RbacAuthorizationTests
{
    private const string Secret = "unit-test-secret-key-that-is-long-enough-1234567890";
    private const string Issuer = "EdgeGateway";
    private const string Audience = "EdgeGatewayApi";

    // ---- yardımcılar ----------------------------------------------------

    /// <summary>Verilen rol/kimlikle geçerli (imzalı, süresi dolmamış) bir JWT üretir.</summary>
    private static string MintToken(string role, string sub = "tester", DateTime? expires = null)
    {
        var key = new SymmetricSecurityKey(Encoding.UTF8.GetBytes(Secret));
        var creds = new SigningCredentials(key, SecurityAlgorithms.HmacSha256);
        var token = new JwtSecurityToken(
            issuer: Issuer,
            audience: Audience,
            claims: new[] { new Claim("sub", sub), new Claim("role", role) },
            notBefore: DateTime.UtcNow.AddMinutes(-1),
            expires: expires ?? DateTime.UtcNow.AddHours(1),
            signingCredentials: creds);

        return new JwtSecurityTokenHandler().WriteToken(token);
    }

    /// <summary>Middleware'i tek bir istek üzerinde çalıştırır ve sonucu döner.</summary>
    private static async Task<(int Status, bool NextCalled)> RunAsync(
        string method, string path, string? role)
    {
        var config = new ConfigurationBuilder()
            .AddInMemoryCollection(new Dictionary<string, string?>
            {
                ["Jwt:Secret"] = Secret,
                ["Jwt:Issuer"] = Issuer,
                ["Jwt:Audience"] = Audience,
            })
            .Build();

        var nextCalled = false;
        RequestDelegate next = ctx =>
        {
            nextCalled = true;
            ctx.Response.StatusCode = 200;
            return Task.CompletedTask;
        };

        var middleware = new JwtAuthMiddleware(next, config, NullLogger<JwtAuthMiddleware>.Instance);

        var context = new DefaultHttpContext();
        context.Request.Method = method;
        context.Request.Path = path;
        context.Response.Body = new MemoryStream();
        if (role is not null)
        {
            context.Request.Headers.Authorization = $"Bearer {MintToken(role)}";
        }

        await middleware.InvokeAsync(context);
        return (context.Response.StatusCode, nextCalled);
    }

    // ---- Kontrol yazma: Operator gerekli --------------------------------

    [Fact]
    public async Task TagWrite_MissingToken_Returns401_AndBlocks()
    {
        var (status, nextCalled) = await RunAsync("POST", "/api/tags/5/write", role: null);

        Assert.Equal(401, status);
        Assert.False(nextCalled, "İşleyici yetkisiz istekte çağrılmamalı.");
    }

    [Fact]
    public async Task TagWrite_ViewerRole_Returns403_AndBlocks()
    {
        var (status, nextCalled) = await RunAsync("POST", "/api/tags/5/write", RbacRoles.Viewer);

        Assert.Equal(403, status);
        Assert.False(nextCalled, "Viewer, kontrol yazma işlemine geçememeli.");
    }

    [Fact]
    public async Task TagWrite_OperatorRole_PassesThrough()
    {
        var (status, nextCalled) = await RunAsync("POST", "/api/tags/5/write", RbacRoles.Operator);

        Assert.Equal(200, status);
        Assert.True(nextCalled, "Operator, kontrol yazma işlemine geçebilmeli.");
    }

    [Fact]
    public async Task TagWrite_AdminRole_PassesThrough()
    {
        var (_, nextCalled) = await RunAsync("POST", "/api/tags/5/write", RbacRoles.Admin);
        Assert.True(nextCalled, "Admin (üst rol), kontrol yazma işlemine geçebilmeli.");
    }

    // ---- SCADA düzen düzenleme: Admin gerekli ---------------------------

    [Fact]
    public async Task LayoutSave_SupervisorRole_Returns403()
    {
        var (status, nextCalled) = await RunAsync("POST", "/api/layouts", RbacRoles.Supervisor);

        Assert.Equal(403, status);
        Assert.False(nextCalled, "Supervisor bile düzen düzenleme için yetersiz (Admin gerekli).");
    }

    [Fact]
    public async Task LayoutSave_AdminRole_PassesThrough()
    {
        var (status, nextCalled) = await RunAsync("POST", "/api/layouts", RbacRoles.Admin);

        Assert.Equal(200, status);
        Assert.True(nextCalled, "Admin, düzen düzenleyebilmeli.");
    }

    [Fact]
    public async Task LayoutDelete_ViewerRole_Returns403()
    {
        var (status, _) = await RunAsync("DELETE", "/api/layouts/abc-123", RbacRoles.Viewer);
        Assert.Equal(403, status);
    }

    // ---- Sistem yapılandırması: Supervisor gerekli ----------------------

    [Fact]
    public async Task ConfigUpdate_OperatorRole_Returns403()
    {
        var (status, nextCalled) = await RunAsync("PUT", "/api/config/deadband", RbacRoles.Operator);

        Assert.Equal(403, status);
        Assert.False(nextCalled, "Operator, sistem yapılandırmasını değiştirememeli.");
    }

    [Fact]
    public async Task ConfigUpdate_SupervisorRole_PassesThrough()
    {
        var (status, nextCalled) = await RunAsync("PUT", "/api/config/deadband", RbacRoles.Supervisor);

        Assert.Equal(200, status);
        Assert.True(nextCalled, "Supervisor, yapılandırmayı değiştirebilmeli.");
    }

    // ---- Etiket yönetimi: Supervisor gerekli ----------------------------

    [Fact]
    public async Task TagCreate_OperatorRole_Returns403()
    {
        // POST /api/tags (yazma değil) → etiket yönetimi → Supervisor gerekir.
        var (status, nextCalled) = await RunAsync("POST", "/api/tags", RbacRoles.Operator);
        Assert.Equal(403, status);
        Assert.False(nextCalled);
    }

    [Fact]
    public async Task TagDelete_OperatorRole_Returns403()
    {
        var (status, _) = await RunAsync("DELETE", "/api/tags/5", RbacRoles.Operator);
        Assert.Equal(403, status);
    }

    [Fact]
    public async Task TagScan_OperatorRole_Returns403()
    {
        var (status, _) = await RunAsync("POST", "/api/tags/discover", RbacRoles.Operator);
        Assert.Equal(403, status);
    }

    [Fact]
    public async Task TagCreate_SupervisorRole_PassesThrough()
    {
        var (status, nextCalled) = await RunAsync("POST", "/api/tags", RbacRoles.Supervisor);
        Assert.Equal(200, status);
        Assert.True(nextCalled);
    }

    [Fact]
    public async Task TagWrite_OperatorRole_StillAllowed_NotBlockedByMgmtRule()
    {
        // Kontrol yazma etiket yönetiminden AYRIDIR: Operator geçebilmeli.
        var (_, nextCalled) = await RunAsync("POST", "/api/tags/5/write", RbacRoles.Operator);
        Assert.True(nextCalled);
    }

    [Fact]
    public async Task GetTags_ViewerRole_PassesThrough()
    {
        // Etiket görüntüleme en az Viewer gerektirir.
        var (status, nextCalled) = await RunAsync("GET", "/api/tags", RbacRoles.Viewer);
        Assert.Equal(200, status);
        Assert.True(nextCalled);
    }

    [Fact]
    public async Task RawHistoryExport_NoToken_Returns401()
    {
        var (status, nextCalled) = await RunAsync(
            "GET", "/api/tags/export/history/raw", role: null);

        Assert.Equal(401, status);
        Assert.False(nextCalled);
    }

    [Fact]
    public async Task RawHistoryExport_ViewerRole_Returns403()
    {
        var (status, nextCalled) = await RunAsync(
            "GET", "/api/tags/export/history/raw", RbacRoles.Viewer);

        Assert.Equal(403, status);
        Assert.False(nextCalled);
    }

    [Fact]
    public async Task RawHistoryExport_SupervisorRole_PassesThrough()
    {
        var (status, nextCalled) = await RunAsync(
            "GET", "/api/tags/export/history/raw", RbacRoles.Supervisor);

        Assert.Equal(200, status);
        Assert.True(nextCalled);
    }

    // ---- Kullanıcı yönetimi: yalnızca Admin -----------------------------

    [Fact]
    public async Task ListUsers_SupervisorRole_Returns403()
    {
        // Kullanıcı yönetimi artık yalnızca Admin (Supervisor bile 403 alır).
        var (status, nextCalled) = await RunAsync("GET", "/api/admin/users", RbacRoles.Supervisor);
        Assert.Equal(403, status);
        Assert.False(nextCalled);
    }

    [Fact]
    public async Task ListUsers_AdminRole_PassesThrough()
    {
        var (status, nextCalled) = await RunAsync("GET", "/api/admin/users", RbacRoles.Admin);
        Assert.Equal(200, status);
        Assert.True(nextCalled);
    }

    [Fact]
    public async Task CreateUser_SupervisorRole_Returns403()
    {
        var (status, _) = await RunAsync("POST", "/api/admin/users", RbacRoles.Supervisor);
        Assert.Equal(403, status);
    }

    // ---- Bakım iş emirleri: Operator+; silme Supervisor ------------------

    [Fact]
    public async Task WorkOrders_ViewerRole_Returns403()
    {
        // Viewer bakım merkezini göremez/erişemez.
        var (status, nextCalled) = await RunAsync("GET", "/api/workorders", RbacRoles.Viewer);
        Assert.Equal(403, status);
        Assert.False(nextCalled);
    }

    [Fact]
    public async Task WorkOrders_OperatorRole_CanListAndCreate()
    {
        var (getStatus, getNext) = await RunAsync("GET", "/api/workorders", RbacRoles.Operator);
        Assert.Equal(200, getStatus);
        Assert.True(getNext);

        var (postStatus, postNext) = await RunAsync("POST", "/api/workorders", RbacRoles.Operator);
        Assert.Equal(200, postStatus);
        Assert.True(postNext);
    }

    [Fact]
    public async Task WorkOrderDelete_OperatorRole_Returns403()
    {
        var (status, _) = await RunAsync("DELETE", "/api/workorders/abc", RbacRoles.Operator);
        Assert.Equal(403, status);
    }

    [Fact]
    public async Task WorkOrderDelete_SupervisorRole_PassesThrough()
    {
        var (status, nextCalled) = await RunAsync("DELETE", "/api/workorders/abc", RbacRoles.Supervisor);
        Assert.Equal(200, status);
        Assert.True(nextCalled);
    }

    // ---- Salt-okuma (GET): varsayılan Viewer+ ---------------------------

    [Fact]
    public async Task GetLayouts_NoToken_Returns401()
    {
        var (status, nextCalled) = await RunAsync("GET", "/api/layouts", role: null);

        Assert.Equal(401, status);
        Assert.False(nextCalled, "SCADA düzenleri anonim istemciye açıklanmamalı.");
    }

    [Fact]
    public async Task GetLayouts_ViewerRole_PassesThrough()
    {
        var (status, nextCalled) = await RunAsync("GET", "/api/layouts", RbacRoles.Viewer);

        Assert.Equal(200, status);
        Assert.True(nextCalled);
    }

    [Fact]
    public async Task GetConfig_NoToken_Returns401()
    {
        var (status, nextCalled) = await RunAsync("GET", "/api/config", role: null);
        Assert.Equal(401, status);
        Assert.False(nextCalled, "Çalışma zamanı yapılandırması anonim istemciye açıklanmamalı.");
    }

    [Fact]
    public async Task GetConfig_ViewerRole_Returns403()
    {
        var (status, nextCalled) = await RunAsync("GET", "/api/config", RbacRoles.Viewer);
        Assert.Equal(StatusCodes.Status403Forbidden, status);
        Assert.False(nextCalled);
    }

    [Fact]
    public async Task GetConfig_SupervisorRole_PassesThrough()
    {
        var (status, nextCalled) = await RunAsync("GET", "/api/config", RbacRoles.Supervisor);
        Assert.Equal(200, status);
        Assert.True(nextCalled);
    }

    [Fact]
    public async Task AlarmAcknowledge_NoToken_Returns401()
    {
        var (status, nextCalled) = await RunAsync("POST", "/api/alarms/7/acknowledge", role: null);
        Assert.Equal(401, status);
        Assert.False(nextCalled);
    }

    [Fact]
    public async Task AlarmAcknowledge_OperatorRole_PassesThrough()
    {
        var (status, nextCalled) = await RunAsync(
            "POST", "/api/alarm-events/7/ack", RbacRoles.Operator);
        Assert.Equal(200, status);
        Assert.True(nextCalled);
    }

    [Fact]
    public async Task AlarmRuleMutation_OperatorRole_Returns403()
    {
        var (status, nextCalled) = await RunAsync(
            "PUT", "/api/alarm-rules/rule-1", RbacRoles.Operator);
        Assert.Equal(403, status);
        Assert.False(nextCalled);
    }

    [Fact]
    public async Task SmtpTest_NoToken_Returns401()
    {
        var (status, nextCalled) = await RunAsync("POST", "/api/smtp/test", role: null);
        Assert.Equal(401, status);
        Assert.False(nextCalled);
    }

    [Fact]
    public async Task AdminBackup_SupervisorRole_Returns403()
    {
        var (status, nextCalled) = await RunAsync(
            "POST", "/api/admin/backup", RbacRoles.Supervisor);
        Assert.Equal(403, status);
        Assert.False(nextCalled);
    }

    [Fact]
    public async Task UnclassifiedApiRead_DefaultsToViewer()
    {
        var (anonymousStatus, anonymousNext) = await RunAsync(
            "GET", "/api/future-feature/state", role: null);
        Assert.Equal(401, anonymousStatus);
        Assert.False(anonymousNext);

        var (viewerStatus, viewerNext) = await RunAsync(
            "GET", "/api/future-feature/state", RbacRoles.Viewer);
        Assert.Equal(200, viewerStatus);
        Assert.True(viewerNext);
    }

    [Fact]
    public async Task UnclassifiedApiMutation_DefaultsToSupervisor()
    {
        var (operatorStatus, operatorNext) = await RunAsync(
            "PATCH", "/api/future-feature/state", RbacRoles.Operator);
        Assert.Equal(403, operatorStatus);
        Assert.False(operatorNext);

        var (supervisorStatus, supervisorNext) = await RunAsync(
            "PATCH", "/api/future-feature/state", RbacRoles.Supervisor);
        Assert.Equal(200, supervisorStatus);
        Assert.True(supervisorNext);
    }

    // ---- Rol seviyesi eşlemesi ------------------------------------------

    [Theory]
    [InlineData("admin", RbacRoleLevel.Admin)]
    [InlineData("supervisor", RbacRoleLevel.Supervisor)]
    [InlineData("operator", RbacRoleLevel.Operator)]
    [InlineData("viewer", RbacRoleLevel.Viewer)]
    [InlineData("ADMIN", RbacRoleLevel.Admin)]     // büyük/küçük harf duyarsız
    [InlineData("unknown-role", RbacRoleLevel.Invalid)]
    [InlineData(null, RbacRoleLevel.Invalid)]
    public void ToLevel_MapsRoleToExpectedLevel(string? role, RbacRoleLevel expected)
    {
        Assert.Equal(expected, RbacRoles.ToLevel(role));
    }

    [Theory]
    [InlineData("role")]
    [InlineData(ClaimTypes.Role)]
    public async Task HierarchicalPolicy_AdminSatisfiesSupervisor_ForRawOrMappedClaim(string claimType)
    {
        var requirement = new RbacRequirement(RbacRoleLevel.Supervisor);
        var principal = new ClaimsPrincipal(
            new ClaimsIdentity(new[] { new Claim(claimType, RbacRoles.Admin) }, "test"));
        var context = new AuthorizationHandlerContext(
            new[] { requirement }, principal, resource: null);

        await new RbacAuthorizationHandler().HandleAsync(context);

        Assert.True(context.HasSucceeded);
    }

    [Fact]
    public async Task ViewerPolicy_DoesNotAuthorizeAnonymousPrincipal()
    {
        var requirement = new RbacRequirement(RbacRoleLevel.Viewer);
        var context = new AuthorizationHandlerContext(
            new[] { requirement },
            new ClaimsPrincipal(new ClaimsIdentity()),
            resource: null);

        await new RbacAuthorizationHandler().HandleAsync(context);

        Assert.False(context.HasSucceeded);
    }

    [Fact]
    public async Task ViewerPolicy_DoesNotAuthorizeAuthenticatedUnknownRole()
    {
        var requirement = new RbacRequirement(RbacRoleLevel.Viewer);
        var principal = new ClaimsPrincipal(
            new ClaimsIdentity(new[] { new Claim("role", "unknown-role") }, "test"));
        var context = new AuthorizationHandlerContext(
            new[] { requirement }, principal, resource: null);

        await new RbacAuthorizationHandler().HandleAsync(context);

        Assert.False(context.HasSucceeded);
    }

    [Fact]
    public async Task InvalidToken_LogsConciseReasonWithoutExceptionStack()
    {
        var config = new ConfigurationBuilder()
            .AddInMemoryCollection(new Dictionary<string, string?>
            {
                ["Jwt:Secret"] = Secret,
                ["Jwt:Issuer"] = Issuer,
                ["Jwt:Audience"] = Audience,
            })
            .Build();
        var logger = new CapturingLogger<JwtAuthMiddleware>();
        var middleware = new JwtAuthMiddleware(
            _ => Task.CompletedTask,
            config,
            logger);
        var context = new DefaultHttpContext();
        context.Request.Method = HttpMethods.Get;
        context.Request.Path = "/api/config";
        context.Request.Headers.Authorization = "Bearer malformed-token";
        context.Response.Body = new MemoryStream();

        await middleware.InvokeAsync(context);

        Assert.Equal(StatusCodes.Status401Unauthorized, context.Response.StatusCode);
        Assert.Contains(logger.Entries, entry => entry.Message.Contains("Reason:", StringComparison.Ordinal));
        Assert.All(logger.Entries, entry => Assert.Null(entry.Exception));
    }

    private sealed class CapturingLogger<T> : ILogger<T>
    {
        public List<(LogLevel Level, Exception? Exception, string Message)> Entries { get; } = [];

        public IDisposable? BeginScope<TState>(TState state) where TState : notnull => null;

        public bool IsEnabled(LogLevel logLevel) => true;

        public void Log<TState>(
            LogLevel logLevel,
            EventId eventId,
            TState state,
            Exception? exception,
            Func<TState, Exception?, string> formatter)
        {
            Entries.Add((logLevel, exception, formatter(state, exception)));
        }
    }
}

#pragma warning restore CS0618
