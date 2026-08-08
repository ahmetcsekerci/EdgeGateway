using EdgeGateway.Core.Security;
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
        Assert.StartsWith("pbkdf2$", hash);
        Assert.True(PasswordHasher.Verify("Sup3rSecret!", hash));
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
}
