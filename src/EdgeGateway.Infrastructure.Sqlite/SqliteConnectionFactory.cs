using Microsoft.Data.Sqlite;
using Microsoft.Extensions.Options;

namespace EdgeGateway.Infrastructure.Sqlite;

/// <summary>
/// Bağlantı cümlesinden açık bir <see cref="SqliteConnection"/> üreten ve her
/// bağlantıda ortak PRAGMA ayarlarını uygulayan fabrika.
/// </summary>
public sealed class SqliteConnectionFactory : ISqliteConnectionFactory
{
    private readonly string _connectionString;

    public SqliteConnectionFactory(IOptions<SqliteOptions> options)
    {
        _connectionString = options.Value.ConnectionString;
    }

    /// <inheritdoc />
    public SqliteConnection CreateConnection()
    {
        var connection = new SqliteConnection(_connectionString);
        connection.Open();

        using var command = connection.CreateCommand();
        command.CommandText = """
            PRAGMA journal_mode=WAL;
            PRAGMA synchronous=NORMAL;
            PRAGMA cache_size=-64000;
            PRAGMA busy_timeout=5000;
            """;
        command.ExecuteNonQuery();

        return connection;
    }
}
