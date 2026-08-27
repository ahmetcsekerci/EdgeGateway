using System.Security.Cryptography;

namespace EdgeGateway.Core.Security;

/// <summary>
/// PBKDF2 (SHA-256) tabanlı parola özetleme. Harici bağımlılık yoktur; Native
/// AOT ile uyumludur. Saklanan biçim:
///   <c>pbkdf2$&lt;iterations&gt;$&lt;saltBase64&gt;$&lt;hashBase64&gt;</c>
/// </summary>
public static class PasswordHasher
{
    // OWASP's current PBKDF2-HMAC-SHA256 baseline. The iteration count remains
    // encoded in each digest so older records can be upgraded after login.
    private const int Iterations = 600_000;
    private const int MaximumAcceptedIterations = 2_000_000;
    private const int SaltSize = 16; // bytes
    private const int KeySize = 32; // bytes (256-bit)

    /// <summary>Parolayı rastgele tuzla özetler ve saklanabilir dizge döner.</summary>
    public static string Hash(string password)
    {
        var salt = RandomNumberGenerator.GetBytes(SaltSize);
        var hash = Rfc2898DeriveBytes.Pbkdf2(
            password, salt, Iterations, HashAlgorithmName.SHA256, KeySize);

        return $"pbkdf2${Iterations}${Convert.ToBase64String(salt)}${Convert.ToBase64String(hash)}";
    }

    /// <summary>
    /// Parolayı saklanan özetle karşılaştırır. Zamanlama-güvenli karşılaştırma.
    /// Biçim tanınmazsa <c>false</c> döner.
    /// </summary>
    public static bool Verify(string password, string stored)
    {
        if (string.IsNullOrEmpty(stored)) return false;

        var parts = stored.Split('$');
        if (parts.Length != 4 || parts[0] != "pbkdf2") return false;

        if (!int.TryParse(parts[1], out var iterations)
            || iterations <= 0
            || iterations > MaximumAcceptedIterations) return false;

        byte[] salt;
        byte[] expected;
        try
        {
            salt = Convert.FromBase64String(parts[2]);
            expected = Convert.FromBase64String(parts[3]);
        }
        catch (FormatException)
        {
            return false;
        }

        if (salt.Length != SaltSize || expected.Length != KeySize) return false;

        var actual = Rfc2898DeriveBytes.Pbkdf2(
            password, salt, iterations, HashAlgorithmName.SHA256, expected.Length);

        return CryptographicOperations.FixedTimeEquals(actual, expected);
    }

    /// <summary>Whether a valid legacy digest should be upgraded after authentication.</summary>
    public static bool NeedsRehash(string stored)
    {
        var parts = stored?.Split('$');
        return parts is not { Length: 4 }
            || !string.Equals(parts[0], "pbkdf2", StringComparison.Ordinal)
            || !int.TryParse(parts[1], out var iterations)
            || iterations < Iterations;
    }
}

public static class PasswordPolicy
{
    public const int MinimumLength = 12;
    public const int MaximumLength = 128;

    public static bool IsValidNewPassword(string? password) =>
        !string.IsNullOrWhiteSpace(password)
        && password.Length is >= MinimumLength and <= MaximumLength;
}
