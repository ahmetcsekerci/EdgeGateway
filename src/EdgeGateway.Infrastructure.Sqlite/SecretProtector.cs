using System.Security.Cryptography;
using System.Text;

namespace EdgeGateway.Infrastructure.Sqlite;

/// <summary>
/// Diskte saklanan sırları (SMTP parolası vb.) AES-GCM ile şifreler.
///
/// Anahtar, <c>EDGE_SECRET_KEY</c> ortam değişkeninden (yoksa <c>Jwt__Secret</c>)
/// PBKDF2 ile türetilir. Bu, parolanın veritabanı dosyası çalındığında düz metin
/// okunmasını engeller; anahtarın kendisi ortam/secret yöneticisinde tutulmalıdır.
///
/// SINIRLAMA: Anahtar değişirse mevcut şifreli değerler çözülemez — parolanın
/// yeniden girilmesi gerekir. <see cref="TryUnprotect"/> bu durumda false döner.
/// </summary>
public static class SecretProtector
{
    private const string Prefix = "aesgcm:";
    private const int NonceSize = 12;   // AES-GCM standart nonce
    private const int TagSize = 16;     // AES-GCM kimlik doğrulama etiketi
    private const int KeySize = 32;     // AES-256

    private static readonly byte[] Salt = "EdgeGateway.SecretProtector.v1"u8.ToArray();

    private static byte[] DeriveKey()
    {
        var material =
            Environment.GetEnvironmentVariable("EDGE_SECRET_KEY")
            ?? Environment.GetEnvironmentVariable("Jwt__Secret")
            ?? "EdgeGateway-DefaultSecret-ChangeMe!";

        return Rfc2898DeriveBytes.Pbkdf2(
            Encoding.UTF8.GetBytes(material),
            Salt,
            iterations: 100_000,
            HashAlgorithmName.SHA256,
            KeySize);
    }

    /// <summary>Düz metni şifreler ve "aesgcm:base64" biçiminde döndürür.</summary>
    public static string Protect(string plainText)
    {
        if (string.IsNullOrEmpty(plainText))
        {
            return string.Empty;
        }

        var key = DeriveKey();
        var plain = Encoding.UTF8.GetBytes(plainText);
        var nonce = RandomNumberGenerator.GetBytes(NonceSize);
        var cipher = new byte[plain.Length];
        var tag = new byte[TagSize];

        using (var aes = new AesGcm(key, TagSize))
        {
            aes.Encrypt(nonce, plain, cipher, tag);
        }

        // nonce | tag | ciphertext
        var payload = new byte[NonceSize + TagSize + cipher.Length];
        nonce.CopyTo(payload, 0);
        tag.CopyTo(payload, NonceSize);
        cipher.CopyTo(payload, NonceSize + TagSize);

        return Prefix + Convert.ToBase64String(payload);
    }

    /// <summary>
    /// Şifreli değeri çözer. Anahtar değişmiş veya veri bozulmuşsa
    /// <c>false</c> döner (istisna fırlatmaz).
    /// </summary>
    public static bool TryUnprotect(string? protectedValue, out string plainText)
    {
        plainText = string.Empty;

        if (string.IsNullOrEmpty(protectedValue))
        {
            return false;
        }

        // Şifrelenmemiş eski kayıtlar (geriye dönük uyumluluk).
        if (!protectedValue.StartsWith(Prefix, StringComparison.Ordinal))
        {
            plainText = protectedValue;
            return true;
        }

        try
        {
            var payload = Convert.FromBase64String(protectedValue[Prefix.Length..]);
            if (payload.Length < NonceSize + TagSize)
            {
                return false;
            }

            var nonce = payload.AsSpan(0, NonceSize);
            var tag = payload.AsSpan(NonceSize, TagSize);
            var cipher = payload.AsSpan(NonceSize + TagSize);
            var plain = new byte[cipher.Length];

            using (var aes = new AesGcm(DeriveKey(), TagSize))
            {
                aes.Decrypt(nonce, cipher, tag, plain);
            }

            plainText = Encoding.UTF8.GetString(plain);
            return true;
        }
        catch (CryptographicException)
        {
            // Anahtar değişmiş veya veri bozulmuş.
            return false;
        }
        catch (FormatException)
        {
            return false;
        }
    }
}
