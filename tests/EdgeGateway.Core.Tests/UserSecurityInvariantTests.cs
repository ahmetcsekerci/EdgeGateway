using EdgeGateway.Core.Models;
using EdgeGateway.Infrastructure.Sqlite;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Options;

namespace EdgeGateway.Core.Tests;

public sealed class UserSecurityInvariantTests : IAsyncLifetime
{
    private readonly string _directory = Path.Combine(Path.GetTempPath(), "edge-user-security-" + Guid.NewGuid().ToString("N"));
    private SqliteUserRepository _repository = null!;

    public async Task InitializeAsync()
    {
        Directory.CreateDirectory(_directory);
        var factory = new SqliteConnectionFactory(
            Options.Create(new SqliteOptions { ConnectionString = $"Data Source={Path.Combine(_directory, "users.db")}" }),
            NullLogger<SqliteConnectionFactory>.Instance);
        await new SqliteMigrator(factory).MigrateAsync();
        _repository = new SqliteUserRepository(factory);
    }

    [Fact]
    public async Task Security_sensitive_changes_increment_the_session_version()
    {
        var id = await CreateAsync("operator", "operator");
        var initial = await _repository.GetByIdAsync(id);

        Assert.True(await _repository.UpdateWithAdminInvariantAsync(
            id, "Operator", "viewer", true, "", null, null, true));
        var updated = await _repository.GetByIdAsync(id);
        Assert.Equal(initial!.SecurityVersion + 1, updated!.SecurityVersion);

        Assert.True(await _repository.SetPasswordHashAsync(id, "replacement-hash"));
        Assert.Equal(updated.SecurityVersion + 1, (await _repository.GetByIdAsync(id))!.SecurityVersion);
    }

    [Fact]
    public async Task Concurrent_admin_demotions_cannot_remove_every_enabled_admin()
    {
        var first = await CreateAsync("admin-one", "admin");
        var second = await CreateAsync("admin-two", "admin");

        var attempts = await Task.WhenAll(
            _repository.UpdateWithAdminInvariantAsync(first, "One", "viewer", true, "", null, null, true),
            _repository.UpdateWithAdminInvariantAsync(second, "Two", "viewer", true, "", null, null, true));

        Assert.Single(attempts, x => x);
        Assert.Single(await _repository.GetAllAsync(), x => x.Enabled && x.Role == "admin");
    }

    [Fact]
    public async Task Final_enabled_admin_cannot_be_deleted()
    {
        var id = await CreateAsync("only-admin", "admin");
        Assert.False(await _repository.DeleteWithAdminInvariantAsync(id));
        Assert.NotNull(await _repository.GetByIdAsync(id));
    }

    private Task<long> CreateAsync(string username, string role) => _repository.CreateAsync(new UserAccount
    {
        Username = username,
        PasswordHash = "test-hash",
        FullName = username,
        Role = role,
        Enabled = true,
        CreatedAt = DateTimeOffset.UtcNow
    });

    public Task DisposeAsync()
    {
        if (Directory.Exists(_directory)) Directory.Delete(_directory, recursive: true);
        return Task.CompletedTask;
    }
}
