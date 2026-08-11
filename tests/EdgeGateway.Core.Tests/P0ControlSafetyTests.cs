using EdgeGateway.Core.Abstractions;
using EdgeGateway.Core.Models;
using EdgeGateway.Host.Adapters;
using EdgeGateway.Host.Api;
using EdgeGateway.Host.Scada;
using EdgeGateway.Infrastructure.Sqlite;
using Microsoft.AspNetCore.SignalR;
using Microsoft.Data.Sqlite;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Options;
using NSubstitute;
using Xunit;

namespace EdgeGateway.Core.Tests;

public sealed class P0ControlSafetyTests
{
    [Fact]
    public async Task Write_WithoutExplicitAdapterInstance_IsRejectedAndAudited()
    {
        var fixture = CreateDatabase();
        try
        {
            await new SqliteMigrator(fixture.Factory).MigrateAsync();
            var tags = Substitute.For<ITagRepository>();
            tags.GetByIdAsync(7, Arg.Any<CancellationToken>()).Returns(new TagDefinition
            {
                Id = 7,
                TagId = "Pump.Speed.Setpoint",
                Address = "ns=2;s=Pump.Speed.Setpoint",
                Protocol = "OpcUa",
                AdapterInstance = string.Empty,
                Writable = true,
            });

            var service = new TagWriteService(
                tags,
                new ProtocolAdapterRegistry(NullLogger<ProtocolAdapterRegistry>.Instance),
                fixture.Factory,
                Substitute.For<IHubContext<EdgeHub>>(),
                NullLogger<TagWriteService>.Instance);

            var result = await service.WriteAsync(7, 55.0, "operator-1");

            Assert.False(result.Success);
            Assert.True(result.AuditLogId > 0);
            Assert.Contains("AdapterInstance", result.Error, StringComparison.Ordinal);

            var audit = await service.GetAuditLogAsync("Pump.Speed.Setpoint");
            var row = Assert.Single(audit);
            Assert.Equal("Rejected", row.Status);
            Assert.Equal("operator-1", row.UserId);
            Assert.Equal(55.0, row.NewValue);
        }
        finally
        {
            fixture.Dispose();
        }
    }

    [Fact]
    public async Task RejectedWrite_FailsClosed_WhenAuditStoreIsUnavailable()
    {
        var fixture = CreateDatabase();
        try
        {
            // Deliberately do not run migrations: audit persistence must fail.
            var tags = Substitute.For<ITagRepository>();
            tags.GetByIdAsync(8, Arg.Any<CancellationToken>()).Returns(new TagDefinition
            {
                Id = 8,
                TagId = "Valve.Command",
                Address = "ns=2;s=Valve.Command",
                Writable = false,
            });

            var service = new TagWriteService(
                tags,
                new ProtocolAdapterRegistry(NullLogger<ProtocolAdapterRegistry>.Instance),
                fixture.Factory,
                Substitute.For<IHubContext<EdgeHub>>(),
                NullLogger<TagWriteService>.Instance);

            var error = await Assert.ThrowsAsync<InvalidOperationException>(() =>
                service.WriteAsync(8, 1.0, "operator-2"));

            Assert.Contains("audit persistence failed", error.Message, StringComparison.OrdinalIgnoreCase);
        }
        finally
        {
            fixture.Dispose();
        }
    }

    private static DatabaseFixture CreateDatabase()
    {
        var directory = Path.Combine(Path.GetTempPath(), "edgegateway-control-p0", Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(directory);
        var factory = new SqliteConnectionFactory(
            Options.Create(new SqliteOptions { ConnectionString = $"Data Source={Path.Combine(directory, "control.db")}" }),
            NullLogger<SqliteConnectionFactory>.Instance);
        return new DatabaseFixture(directory, factory);
    }

    private sealed class DatabaseFixture(string directory, SqliteConnectionFactory factory) : IDisposable
    {
        public SqliteConnectionFactory Factory { get; } = factory;

        public void Dispose()
        {
            SqliteConnection.ClearAllPools();
            if (Directory.Exists(directory)) Directory.Delete(directory, recursive: true);
        }
    }
}
