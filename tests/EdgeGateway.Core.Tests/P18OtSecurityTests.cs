using EdgeGateway.Core.Security;

namespace EdgeGateway.Core.Tests;
public sealed class P18OtSecurityTests
{
    [Fact] public void Expiry_status_is_deterministic() { var now = DateTimeOffset.UtcNow; var c = new CertificateInventoryItem("1","s","AA",now.AddDays(-1),now.AddDays(5),CertificateTrustState.Pending); Assert.Equal(CertificateExpiryStatus.Expiring, c.ExpiryStatus(now, TimeSpan.FromDays(30))); }
    [Fact] public void Redactor_never_returns_plaintext_secrets() { var result = SecretRedactor.Redact(new Dictionary<string,string?> { ["Jwt:Secret"]="unsafe", ["Mode"]="HA" }); Assert.Equal("[REDACTED]", result["Jwt:Secret"]); Assert.Equal("HA", result["Mode"]); }
    [Fact] public async Task File_provider_rejects_traversal() { var p = new FileSecretProvider(Path.GetTempPath()); await Assert.ThrowsAsync<ArgumentException>(async () => await p.GetSecretAsync("../secret")); }
}
