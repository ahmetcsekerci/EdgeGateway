using EdgeGateway.Host.Deployment;
using Microsoft.Data.Sqlite;
using Microsoft.Extensions.Configuration;

namespace EdgeGateway.Core.Tests;

public sealed class RecoveryAuditStoreTests
{
    [Fact]
    public async Task Ledger_preserves_actor_plan_hash_and_chain_integrity()
    {
        using var scope = new TempScope();
        var store = new RecoveryAuditStore(Configuration(scope.Root), TimeProvider.System);

        await store.AppendAsync(
            "admin-a",
            "Stage",
            "Authorized",
            planId: "plan-1",
            backupFile: "edgegateway_a.db",
            sha256: new string('a', 64),
            reason: "change-42");
        await store.AppendAsync(
            "admin-b",
            "Execute",
            "Authorized",
            planId: "plan-1",
            backupFile: "edgegateway_a.db",
            sha256: new string('a', 64),
            reason: "change-42");

        var history = await store.ReadAsync();

        Assert.True(history.IntegrityValid, history.IntegrityError);
        Assert.Equal(2, history.TotalEntries);
        Assert.Equal("Execute", history.Entries[0].Action);
        Assert.Equal("admin-b", history.Entries[0].Actor);
        Assert.Equal(history.Entries[1].EntryHash, history.Entries[0].PreviousHash);
    }

    [Fact]
    public async Task Modified_ledger_entry_is_reported_as_integrity_failure()
    {
        using var scope = new TempScope();
        var store = new RecoveryAuditStore(Configuration(scope.Root), TimeProvider.System);
        await store.AppendAsync("admin", "Stage", "Authorized", backupFile: "edgegateway_a.db");
        await store.AppendAsync("admin", "Execute", "Authorized", backupFile: "edgegateway_a.db");

        var ledger = Path.Combine(scope.Root, "recovery", "recovery-audit.ndjson");
        var text = await File.ReadAllTextAsync(ledger);
        await File.WriteAllTextAsync(ledger, text.Replace("Authorized", "Tampered", StringComparison.Ordinal));

        var history = await store.ReadAsync();

        Assert.False(history.IntegrityValid);
        Assert.NotNull(history.IntegrityError);
    }

    private static IConfiguration Configuration(string root) =>
        new ConfigurationBuilder().AddInMemoryCollection(new Dictionary<string, string?>
        {
            ["Sqlite:ConnectionString"] = new SqliteConnectionStringBuilder
            {
                DataSource = Path.Combine(root, "edgegateway.db"),
                Pooling = false,
            }.ToString(),
        }).Build();

    private sealed class TempScope : IDisposable
    {
        public TempScope()
        {
            Root = Path.Combine(Path.GetTempPath(), "edgegateway-recovery-audit-tests", Guid.NewGuid().ToString("N"));
            Directory.CreateDirectory(Root);
        }

        public string Root { get; }

        public void Dispose()
        {
            try { Directory.Delete(Root, recursive: true); } catch { }
        }
    }
}
