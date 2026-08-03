using Microsoft.Data.Sqlite;

namespace EdgeGateway.Infrastructure.Sqlite;

/// <summary>
/// SQLite bağlantısı üreten fabrika sözleşmesi. Üretilen her bağlantıya ortak
/// PRAGMA ayarları (WAL, synchronous, cache_size, busy_timeout) uygulanır.
/// </summary>
public interface ISqliteConnectionFactory
{
    /// <summary>Yapılandırılmış ve açık yeni bir <see cref="SqliteConnection"/> döndürür.</summary>
    SqliteConnection CreateConnection();
}
