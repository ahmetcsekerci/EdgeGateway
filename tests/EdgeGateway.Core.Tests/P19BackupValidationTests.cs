using EdgeGateway.Core.Deployment;
namespace EdgeGateway.Core.Tests;
public sealed class P19BackupValidationTests
{
    [Fact] public async Task Missing_manifest_fails_closed() { var dir=Directory.CreateTempSubdirectory(); try { Assert.False((await BackupValidator.ValidateAsync(dir.FullName, 1)).IsValid); } finally { dir.Delete(true); } }
    [Fact] public void Unsafe_downgrade_and_live_leader_upgrade_are_rejected() { Assert.Throws<InvalidOperationException>(()=>UpgradeSafety.EnsureCompatible(3,2,false,false)); Assert.Throws<InvalidOperationException>(()=>UpgradeSafety.EnsureCompatible(2,2,true,true)); }
}
