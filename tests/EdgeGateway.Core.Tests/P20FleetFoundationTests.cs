using EdgeGateway.Core.Fleet;
namespace EdgeGateway.Core.Tests;
public sealed class P20FleetFoundationTests
{
    [Fact] public void Identity_is_stable_and_configuration_hash_is_deterministic() { var dir=Directory.CreateTempSubdirectory(); try { var p=Path.Combine(dir.FullName,"node-id"); Assert.Equal(GatewayIdentity.GetOrCreate(p),GatewayIdentity.GetOrCreate(p)); Assert.Equal(GatewayIdentity.ConfigurationFingerprint("{}"),GatewayIdentity.ConfigurationFingerprint("{}")); } finally { dir.Delete(true); } }
    [Fact] public void Heartbeat_contract_has_no_remote_control_surface() { Assert.DoesNotContain(typeof(FleetHeartbeat).GetProperties(), p => p.Name.Contains("Command") || p.Name.Contains("Write")); }
}
