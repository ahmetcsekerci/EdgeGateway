using EdgeGateway.Core.Security;
using System.Security.Cryptography;
using Xunit;

namespace EdgeGateway.Core.Tests;

/// <summary>
/// <see cref="PasswordHasher"/> (PBKDF2-SHA256) için testler. Kullanıcı
/// yönetimi kimlik doğrulamasının temeli.
/// </summary>
public sealed class PasswordHasherTests
{
    [Fact]
    public void Hash_ProducesVerifiableDigest()
    {
        var hash = PasswordHasher.Hash("Sup3rSecret!");
        Assert.StartsWith("pbkdf2$600000$", hash);
        Assert.True(PasswordHasher.Verify("Sup3rSecret!", hash));
        Assert.False(PasswordHasher.NeedsRehash(hash));
    }

    [Fact]
    public void Verify_RejectsWrongPassword()
    {
        var hash = PasswordHasher.Hash("correct-horse");
        Assert.False(PasswordHasher.Verify("battery-staple", hash));
    }

    [Fact]
    public void Hash_IsSaltedSoDigestsDiffer()
    {
        var a = PasswordHasher.Hash("same-password");
        var b = PasswordHasher.Hash("same-password");
        Assert.NotEqual(a, b); // random salt → different stored strings
        Assert.True(PasswordHasher.Verify("same-password", a));
        Assert.True(PasswordHasher.Verify("same-password", b));
    }

    [Theory]
    [InlineData("")]
    [InlineData("not-a-valid-format")]
    [InlineData("pbkdf2$onlytwo")]
    [InlineData("pbkdf2$abc$salt$hash")] // non-numeric iterations
    public void Verify_HandlesMalformedStoredValue(string stored)
    {
        Assert.False(PasswordHasher.Verify("anything", stored));
    }

    [Fact]
    public void LegacyWorkFactor_VerifiesAndRequestsUpgrade()
    {
        const string password = "legacy-password";
        var salt = RandomNumberGenerator.GetBytes(16);
        var digest = Rfc2898DeriveBytes.Pbkdf2(
            password, salt, 100_000, HashAlgorithmName.SHA256, 32);
        var stored = $"pbkdf2$100000${Convert.ToBase64String(salt)}${Convert.ToBase64String(digest)}";

        Assert.True(PasswordHasher.Verify(password, stored));
        Assert.True(PasswordHasher.NeedsRehash(stored));
    }

    [Fact]
    public void Verify_RejectsUnboundedWorkFactorBeforeExpensiveDerivation()
    {
        var salt = Convert.ToBase64String(new byte[16]);
        var digest = Convert.ToBase64String(new byte[32]);
        Assert.False(PasswordHasher.Verify("anything", $"pbkdf2$999999999${salt}${digest}"));
    }

    [Theory]
    [InlineData("short", false)]
    [InlineData("twelve-chars", true)]
    public void NewPasswordPolicy_EnforcesProductionLength(string password, bool expected) =>
        Assert.Equal(expected, PasswordPolicy.IsValidNewPassword(password));
}
