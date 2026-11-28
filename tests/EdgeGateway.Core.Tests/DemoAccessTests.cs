using EdgeGateway.Core.Models;
using EdgeGateway.Core.Security;
using EdgeGateway.Host.Api;
using EdgeGateway.Infrastructure.Sqlite;
using Microsoft.AspNetCore.Http;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Options;
using NSubstitute;

namespace EdgeGateway.Core.Tests;

public sealed class DemoAccessTests : IAsyncLifetime
{
    private readonly string _directory = Path.Combine(Path.GetTempPath(), "edge-demo-" + Guid.NewGuid().ToString("N"));
    private SqliteUserRepository _users = null!;

    public async Task InitializeAsync()
    {
        Directory.CreateDirectory(_directory);
        var factory = new SqliteConnectionFactory(
            Options.Create(new SqliteOptions { ConnectionString = $"Data Source={Path.Combine(_directory, "users.db")}" }),
            NullLogger<SqliteConnectionFactory>.Instance);
        await new SqliteMigrator(factory).MigrateAsync();
        _users = new SqliteUserRepository(factory);
    }

    [Fact]
    public async Task Existing_database_gets_working_demo_login_without_changing_original_admin()
    {
        var originalHash = PasswordHasher.Hash("original-admin-password");
        var originalId = await _users.CreateAsync(new UserAccount
        {
            Username = "admin", PasswordHash = originalHash, Role = "admin", Enabled = true,
        });
        var configuration = Configuration(enabled: true);
        var environment = Environment(Environments.Development);

        await DemoAccess.EnsureAccountAsync(_users, configuration, environment);
        var demo = await _users.GetByUsernameAsync(DemoAccess.Username);
        Assert.NotNull(demo);
        Assert.True(demo.Enabled);
        Assert.Equal("admin", demo.Role);
        Assert.True(PasswordHasher.Verify(DemoAccess.Password, demo.PasswordHash));
        Assert.Equal(originalHash, (await _users.GetByIdAsync(originalId))!.PasswordHash);

        // Repeated startup must not rotate passwords or invalidate active sessions.
        await DemoAccess.EnsureAccountAsync(_users, configuration, environment);
        Assert.Equal(2, await _users.CountAsync());
        Assert.Equal(demo.SecurityVersion, (await _users.GetByIdAsync(demo.Id))!.SecurityVersion);

        var result = await ApiEndpoints.Login(configuration, _users,
            new LoginRequest { Username = DemoAccess.Username, Password = DemoAccess.Password },
            CancellationToken.None);
        var context = Context();
        await result.ExecuteAsync(context);
        Assert.Equal(StatusCodes.Status200OK, context.Response.StatusCode);
        Assert.NotNull((await _users.GetByIdAsync(demo.Id))!.LastLogin);
    }

    [Fact]
    public async Task Restart_repairs_only_the_reserved_demo_account()
    {
        var configuration = Configuration(enabled: true);
        var environment = Environment(Environments.Development);
        await DemoAccess.EnsureAccountAsync(_users, configuration, environment);
        var demo = (await _users.GetByUsernameAsync(DemoAccess.Username))!;
        await _users.SetPasswordHashAsync(demo.Id, PasswordHasher.Hash("changed-demo-password"));
        await _users.UpdateAsync(demo.Id, demo.FullName, "viewer", false, "", null, null, false);

        await DemoAccess.EnsureAccountAsync(_users, configuration, environment);

        var repaired = (await _users.GetByIdAsync(demo.Id))!;
        Assert.True(repaired.Enabled);
        Assert.Equal("admin", repaired.Role);
        Assert.True(PasswordHasher.Verify(DemoAccess.Password, repaired.PasswordHash));
        Assert.True(repaired.SecurityVersion > demo.SecurityVersion);
    }

    [Theory]
    [InlineData("Production", true)]
    [InlineData("Staging", true)]
    [InlineData("Testing", true)]
    [InlineData("Development", false)]
    public async Task Disabled_demo_does_not_create_accounts_or_disclose_credentials(string name, bool enabled)
    {
        var configuration = Configuration(enabled);
        var environment = Environment(name);
        await DemoAccess.EnsureAccountAsync(_users, configuration, environment);
        Assert.Equal(0, await _users.CountAsync());

        var context = Context();
        await DemoAccess.Credentials(configuration, environment, context).ExecuteAsync(context);
        Assert.Equal(StatusCodes.Status204NoContent, context.Response.StatusCode);
        Assert.Equal("no-store", context.Response.Headers.CacheControl);
        Assert.Equal(0, context.Response.Body.Length);
    }

    [Fact]
    public async Task Enabled_demo_returns_the_same_credentials_used_for_login()
    {
        var context = Context();
        await DemoAccess.Credentials(Configuration(true), Environment(Environments.Development), context)
            .ExecuteAsync(context);
        Assert.Equal(StatusCodes.Status200OK, context.Response.StatusCode);
        context.Response.Body.Position = 0;
        using var json = await System.Text.Json.JsonDocument.ParseAsync(context.Response.Body);
        Assert.Equal(DemoAccess.Username, json.RootElement.GetProperty("username").GetString());
        Assert.Equal(DemoAccess.Password, json.RootElement.GetProperty("password").GetString());
        Assert.Equal("no-store", context.Response.Headers.CacheControl);
    }


    [Theory]
    [InlineData("Production", true)]
    [InlineData("Staging", true)]
    [InlineData("Testing", true)]
    [InlineData("Development", false)]
    public async Task Disabled_demo_revokes_an_existing_account_and_preserves_the_private_admin(string name, bool enabled)
    {
        var privateHash = PasswordHasher.Hash("private-administrator-password");
        var privateId = await _users.CreateAsync(new UserAccount
        {
            Username = "private-admin", PasswordHash = privateHash, Role = "admin", Enabled = true,
        });
        await DemoAccess.EnsureAccountAsync(_users, Configuration(true), Environment(Environments.Development));
        var before = (await _users.GetByUsernameAsync(DemoAccess.Username))!;

        await DemoAccess.EnsureAccountAsync(_users, Configuration(enabled), Environment(name));

        var after = (await _users.GetByUsernameAsync(DemoAccess.Username))!;
        Assert.False(after.Enabled);
        Assert.True(after.SecurityVersion > before.SecurityVersion);
        var privateAdmin = (await _users.GetByIdAsync(privateId))!;
        Assert.True(privateAdmin.Enabled);
        Assert.Equal(privateHash, privateAdmin.PasswordHash);

        // Restarting with demo access still off must not repeatedly revoke state.
        await DemoAccess.EnsureAccountAsync(_users, Configuration(enabled), Environment(name));
        Assert.Equal(after.SecurityVersion, (await _users.GetByIdAsync(after.Id))!.SecurityVersion);
    }

    [Fact]
    public async Task Retiring_the_only_demo_administrator_blocks_startup()
    {
        await DemoAccess.EnsureAccountAsync(_users, Configuration(true), Environment(Environments.Development));

        var error = await Assert.ThrowsAsync<InvalidOperationException>(() =>
            DemoAccess.EnsureAccountAsync(_users, Configuration(false), Environment(Environments.Production)));

        Assert.Contains("Provision a private administrator", error.Message);
    }

    [Fact]
    public async Task Reenabling_development_demo_restores_the_reserved_account()
    {
        await _users.CreateAsync(new UserAccount
        {
            Username = "private-admin", PasswordHash = PasswordHasher.Hash("private-administrator-password"),
            Role = "admin", Enabled = true,
        });
        await DemoAccess.EnsureAccountAsync(_users, Configuration(true), Environment(Environments.Development));
        await DemoAccess.EnsureAccountAsync(_users, Configuration(false), Environment(Environments.Development));
        Assert.False((await _users.GetByUsernameAsync(DemoAccess.Username))!.Enabled);

        await DemoAccess.EnsureAccountAsync(_users, Configuration(true), Environment(Environments.Development));

        var demo = (await _users.GetByUsernameAsync(DemoAccess.Username))!;
        Assert.True(demo.Enabled);
        Assert.True(PasswordHasher.Verify(DemoAccess.Password, demo.PasswordHash));
    }

    private static IConfiguration Configuration(bool enabled) => new ConfigurationBuilder()
        .AddInMemoryCollection(new Dictionary<string, string?>
        {
            ["Demo:Enabled"] = enabled.ToString(),
            ["Jwt:Secret"] = "demo-login-unit-test-secret-at-least-32-characters",
        }).Build();

    private static IHostEnvironment Environment(string name)
    {
        var environment = Substitute.For<IHostEnvironment>();
        environment.EnvironmentName.Returns(name);
        return environment;
    }

    private static DefaultHttpContext Context() => new()
    {
        RequestServices = new ServiceCollection().AddLogging().Configure<Microsoft.AspNetCore.Http.Json.JsonOptions>(
            options => options.SerializerOptions.TypeInfoResolverChain.Insert(0, EdgeJsonContext.Default))
            .BuildServiceProvider(),
        Response = { Body = new MemoryStream() },
    };

    public Task DisposeAsync()
    {
        if (Directory.Exists(_directory)) Directory.Delete(_directory, recursive: true);
        return Task.CompletedTask;
    }
}
