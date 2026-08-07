using Microsoft.Data.Sqlite;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;

namespace EdgeGateway.Infrastructure.Sqlite;

/// <summary>
/// Bağlantı cümlesinden açık bir <see cref="SqliteConnection"/> üreten ve her
/// bağlantıda ortak PRAGMA ayarlarını uygulayan fabrika.
///
/// DAYANIKLILIK (macOS / Docker Desktop bağlama noktaları):
///   WAL journal modu, paylaşımlı bellek (-wal / -shm) dosyaları gerektirir.
///   Bazı dosya sistemlerinde (ör. bind-mount edilmiş overlay/SMB) bu
///   "SQLite Error 10: disk I/O error" ile başarısız olur. Bu fabrika WAL'ı
///   dener; başarısız olursa TRUNCATE, sonra DELETE journal moduna düşer.
///   Seçilen mod bir kez çözülür ve önbelleğe alınır (kalıcı DB özelliğidir).
/// </summary>
public sealed class SqliteConnectionFactory : ISqliteConnectionFactory
{
    private static readonly string[] JournalModePreference = { "WAL", "TRUNCATE", "DELETE" };

    private readonly string _connectionString;
    private readonly ILogger<SqliteConnectionFactory>? _logger;
    private readonly object _resolveLock = new();

    /// <summary>Bir kez çözülen journal modu (WAL / TRUNCATE / DELETE).</summary>
    private volatile string? _journalMode;

    public SqliteConnectionFactory(IOptions<SqliteOptions> options, ILogger<SqliteConnectionFactory>? logger = null)
    {
        _connectionString = options.Value.ConnectionString;
        _logger = logger;

        // Veritabanı dosyasının bulunduğu dizinin var olduğundan emin ol —
        // dizin yoksa açılış "unable to open database file" ile patlar.
        EnsureDatabaseDirectory(_connectionString);
    }

    /// <inheritdoc />
    public SqliteConnection CreateConnection()
    {
        var connection = new SqliteConnection(_connectionString);
        connection.Open();
        ApplyPragmas(connection);
        return connection;
    }

    private void ApplyPragmas(SqliteConnection connection)
    {
        var mode = _journalMode ?? ResolveJournalMode(connection);

        // journal_mode zaten çözülürken uygulandı; burada yalnızca hafif,
        // bağlantı-başına ayarları uygula.
        try
        {
            using var command = connection.CreateCommand();
            command.CommandText = $"""
                PRAGMA journal_mode={mode};
                PRAGMA synchronous=NORMAL;
                PRAGMA cache_size=-64000;
                PRAGMA busy_timeout=10000;
                PRAGMA temp_store=MEMORY;
                """;
            command.ExecuteNonQuery();
        }
        catch (SqliteException ex)
        {
            // Son çare: PRAGMA'lar uygulanamasa bile bağlantı kullanılabilir kalsın.
            _logger?.LogWarning(ex,
                "SQLite PRAGMA ayarları uygulanamadı; sürücü varsayılanlarıyla devam ediliyor.");
        }
    }

    /// <summary>
    /// Desteklenen ilk journal modunu (WAL → TRUNCATE → DELETE) belirler ve
    /// önbelleğe alır. WAL bir disk I/O hatası verirse sessizce bir sonrakine geçer.
    /// </summary>
    private string ResolveJournalMode(SqliteConnection connection)
    {
        lock (_resolveLock)
        {
            if (_journalMode is not null)
            {
                return _journalMode;
            }

            foreach (var candidate in JournalModePreference)
            {
                try
                {
                    using var command = connection.CreateCommand();
                    command.CommandText = $"PRAGMA journal_mode={candidate};";
                    var applied = Convert.ToString(command.ExecuteScalar())?.ToUpperInvariant();

                    // PRAGMA journal_mode, YÜRÜRLÜKTEKI modu döndürür. İstediğimiz
                    // modu geri alamadıysak (WAL sessizce reddedilmiş olabilir)
                    // sıradaki adaya geç.
                    if (string.Equals(applied, candidate, StringComparison.Ordinal))
                    {
                        if (candidate != "WAL")
                        {
                            _logger?.LogWarning(
                                "SQLite WAL kullanılamadı; '{Mode}' journal moduna geçildi " +
                                "(disk I/O uyumluluğu — Docker Desktop bağlama noktası olabilir).",
                                candidate);
                        }
                        else
                        {
                            _logger?.LogInformation("SQLite journal modu: WAL.");
                        }

                        _journalMode = candidate;
                        return candidate;
                    }

                    _logger?.LogWarning(
                        "SQLite journal_mode={Candidate} istendi ancak '{Applied}' uygulandı; sıradaki denenecek.",
                        candidate, applied);
                }
                catch (SqliteException ex)
                {
                    _logger?.LogWarning(ex,
                        "SQLite journal_mode={Candidate} başarısız (I/O hatası olabilir); sıradaki deneniyor.",
                        candidate);
                }
            }

            // Hiçbiri raporlanmadıysa DELETE en güvenli varsayımdır.
            _journalMode = "DELETE";
            _logger?.LogWarning("SQLite journal modu belirlenemedi; DELETE varsayıldı.");
            return _journalMode;
        }
    }

    /// <summary>
    /// Bağlantı cümlesindeki "Data Source" dosya yolunun üst dizinini oluşturur.
    /// Bellek içi / paylaşımlı bağlantılarda güvenle atlanır.
    /// </summary>
    private void EnsureDatabaseDirectory(string connectionString)
    {
        try
        {
            var builder = new SqliteConnectionStringBuilder(connectionString);
            var dataSource = builder.DataSource;

            if (string.IsNullOrWhiteSpace(dataSource)
                || dataSource.Equals(":memory:", StringComparison.OrdinalIgnoreCase)
                || dataSource.StartsWith("file::memory:", StringComparison.OrdinalIgnoreCase))
            {
                return;
            }

            var directory = Path.GetDirectoryName(Path.GetFullPath(dataSource));
            if (!string.IsNullOrEmpty(directory) && !Directory.Exists(directory))
            {
                Directory.CreateDirectory(directory);
            }
        }
        catch (Exception ex)
        {
            // Dizin oluşturma başarısızsa açılışta gerçek hata daha açıklayıcı olur.
            _logger?.LogWarning(ex, "SQLite veritabanı dizini hazırlanamadı.");
        }
    }
}
