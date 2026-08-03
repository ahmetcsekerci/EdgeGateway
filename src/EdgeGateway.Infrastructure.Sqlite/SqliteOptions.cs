namespace EdgeGateway.Infrastructure.Sqlite;

/// <summary>
/// SQLite kalıcılık katmanı yapılandırma seçenekleri.
/// </summary>
public sealed class SqliteOptions
{
    /// <summary>appsettings.json içindeki yapılandırma bölümünün adı.</summary>
    public const string SectionName = "Sqlite";

    /// <summary>SQLite bağlantı cümlesi.</summary>
    public string ConnectionString { get; set; } = "Data Source=edgegateway.db";
}
