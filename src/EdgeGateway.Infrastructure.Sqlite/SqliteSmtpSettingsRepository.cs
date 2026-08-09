using EdgeGateway.Core.Abstractions;
using EdgeGateway.Core.Models;

namespace EdgeGateway.Infrastructure.Sqlite;

/// <summary>
/// <c>smtp_settings</c> tek satırlık tablosu üzerinde SMTP yapılandırması.
/// Parola <see cref="SecretProtector"/> ile şifrelenerek saklanır.
/// </summary>
public sealed class SqliteSmtpSettingsRepository : ISmtpSettingsRepository
{
    private const string Columns =
        "host, port, use_ssl, encryption_mode, allow_self_signed, require_auth, timeout_seconds, " +
        "username, password_encrypted, from_email, from_name, recipients, enabled";

    private readonly ISqliteConnectionFactory _db;

    public SqliteSmtpSettingsRepository(ISqliteConnectionFactory db) => _db = db;

    /// <inheritdoc />
    public async Task<SmtpSettings> GetAsync(CancellationToken ct = default)
    {
        using var conn = _db.CreateConnection();
        conn.Open();
        using var cmd = conn.CreateCommand();
        cmd.CommandText = $"SELECT {Columns} FROM smtp_settings WHERE id = 1";

        using var reader = await cmd.ExecuteReaderAsync(ct);
        if (!await reader.ReadAsync(ct))
        {
            return new SmtpSettings();
        }

        return new SmtpSettings
        {
            Host = reader.GetString(0),
            Port = reader.GetInt32(1),
            UseSsl = reader.GetInt32(2) != 0,
            EncryptionMode = reader.GetString(3),
            AllowSelfSignedCerts = reader.GetInt32(4) != 0,
            RequireAuth = reader.GetInt32(5) != 0,
            TimeoutSeconds = reader.GetInt32(6),
            Username = reader.GetString(7),
            PasswordEncrypted = reader.GetString(8),
            FromEmail = reader.GetString(9),
            FromName = reader.GetString(10),
            Recipients = reader.GetString(11),
            Enabled = reader.GetInt32(12) != 0,
        };
    }

    /// <inheritdoc />
    public async Task<SmtpSettings> SaveAsync(
        SmtpSettings settings,
        string? plainPassword,
        CancellationToken ct = default)
    {
        // UI parolayı geri göndermez; boş gelirse mevcut şifreli değer korunur.
        var encrypted = string.IsNullOrEmpty(plainPassword)
            ? (await GetAsync(ct)).PasswordEncrypted
            : SecretProtector.Protect(plainPassword);

        using var conn = _db.CreateConnection();
        conn.Open();
        using var cmd = conn.CreateCommand();
        cmd.CommandText = """
            UPDATE smtp_settings SET
                host = @Host,
                port = @Port,
                use_ssl = @UseSsl,
                encryption_mode = @EncryptionMode,
                allow_self_signed = @AllowSelfSigned,
                require_auth = @RequireAuth,
                timeout_seconds = @TimeoutSeconds,
                username = @Username,
                password_encrypted = @Password,
                from_email = @FromEmail,
                from_name = @FromName,
                recipients = @Recipients,
                enabled = @Enabled
            WHERE id = 1
            """;
        cmd.Parameters.AddWithValue("@Host", settings.Host);
        cmd.Parameters.AddWithValue("@Port", settings.Port);
        cmd.Parameters.AddWithValue("@UseSsl", settings.UseSsl ? 1 : 0);
        cmd.Parameters.AddWithValue("@EncryptionMode", settings.EncryptionMode);
        cmd.Parameters.AddWithValue("@AllowSelfSigned", settings.AllowSelfSignedCerts ? 1 : 0);
        cmd.Parameters.AddWithValue("@RequireAuth", settings.RequireAuth ? 1 : 0);
        cmd.Parameters.AddWithValue("@TimeoutSeconds", settings.TimeoutSeconds);
        cmd.Parameters.AddWithValue("@Username", settings.Username);
        cmd.Parameters.AddWithValue("@Password", encrypted);
        cmd.Parameters.AddWithValue("@FromEmail", settings.FromEmail);
        cmd.Parameters.AddWithValue("@FromName", settings.FromName);
        cmd.Parameters.AddWithValue("@Recipients", settings.Recipients);
        cmd.Parameters.AddWithValue("@Enabled", settings.Enabled ? 1 : 0);

        await cmd.ExecuteNonQueryAsync(ct);

        settings.PasswordEncrypted = encrypted;
        return settings;
    }

    /// <inheritdoc />
    public async Task<string> GetDecryptedPasswordAsync(CancellationToken ct = default)
    {
        var settings = await GetAsync(ct);
        return SecretProtector.TryUnprotect(settings.PasswordEncrypted, out var plain)
            ? plain
            : string.Empty;
    }
}
