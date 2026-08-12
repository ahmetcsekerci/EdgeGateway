using System.Globalization;
using EdgeGateway.Core.Models;

namespace EdgeGateway.Infrastructure.Sqlite;

/// <summary>
/// Native AOT üretimi Dapper row factory'si <c>string → DateTimeOffset</c> dönüşümünü
/// (Convert.DefaultToType) desteklemediği için <see cref="InvalidCastException"/> üretir.
/// Bu nedenle okuma sorgularında zaman damgaları TEXT olarak string DTO'lara alınır ve
/// <see cref="SqliteTimestampParser"/> ile <see cref="DateTimeOffset"/>'a çevrilir.
/// </summary>
public sealed class SensorRowDto
{
    public long Id { get; set; }
    public string TagId { get; set; } = string.Empty;
    public string Timestamp { get; set; } = string.Empty;
    public double Value { get; set; }
    public int Quality { get; set; }
    public string CreatedAt { get; set; } = string.Empty;
}

/// <summary>Zaman serisi okuma DTO'su (AOT güvenli).</summary>
public sealed class DataPointRowDto
{
    public string Timestamp { get; set; } = string.Empty;
    public double Value { get; set; }
}

/// <summary>Etiket tanımı okuma DTO'su (AOT güvenli; zaman damgaları TEXT okunur).</summary>
public sealed class TagRowDto
{
    public long Id { get; set; }
    public string TagId { get; set; } = string.Empty;
    public string Name { get; set; } = string.Empty;
    public string Description { get; set; } = string.Empty;
    public string Unit { get; set; } = string.Empty;
    public bool Enabled { get; set; }
    public string? AssetId { get; set; }
    public string? DeviceId { get; set; }
    public string? SemanticRole { get; set; }
    public string CanonicalPath { get; set; } = string.Empty;
    public string? ScanClassId { get; set; }
    public string? HistorianPolicyId { get; set; }
    public int? StaleAfterMs { get; set; }
    public string Metadata { get; set; } = "{}";
    public int ConfigurationVersion { get; set; }
    public string ConfigurationFingerprint { get; set; } = string.Empty;

    // Protokol eşlemesi: bu alanlar olmadan içe aktarılan etiket hiçbir
    // adaptöre bağlanamaz (abonelik kurulmaz, telemetri akmaz).
    public string Address { get; set; } = string.Empty;
    public string DataType { get; set; } = "float";
    public string Protocol { get; set; } = string.Empty;
    public string AdapterInstance { get; set; } = string.Empty;
    public int ScanRateMs { get; set; }
    public double Deadband { get; set; }

    // Hesaplanan etiket + yazma erişimi
    public bool IsCalculated { get; set; }
    public string Expression { get; set; } = string.Empty;
    public bool Writable { get; set; }

    // Ölçekleme (raw → scaled) parametreleri.
    public double? RawMin { get; set; }
    public double? RawMax { get; set; }
    public double? ScaledMin { get; set; }
    public double? ScaledMax { get; set; }

    public string CreatedAt { get; set; } = string.Empty;
    public string UpdatedAt { get; set; } = string.Empty;

    /// <summary>Satırı çekirdek modele dönüştürür.</summary>
    public TagDefinition ToTagDefinition() => new()
    {
        Id = Id,
        TagId = TagId,
        Name = Name,
        Description = Description,
        Unit = Unit,
        Enabled = Enabled,
        AssetId = AssetId,
        DeviceId = DeviceId,
        SemanticRole = SemanticRole,
        CanonicalPath = CanonicalPath,
        ScanClassId = ScanClassId,
        HistorianPolicyId = HistorianPolicyId,
        StaleAfterMs = StaleAfterMs,
        Metadata = Metadata,
        ConfigurationVersion = ConfigurationVersion,
        ConfigurationFingerprint = ConfigurationFingerprint,
        Address = Address,
        DataType = DataType,
        Protocol = Protocol,
        AdapterInstance = AdapterInstance,
        ScanRateMs = ScanRateMs,
        Deadband = Deadband,
        IsCalculated = IsCalculated,
        Expression = Expression,
        Writable = Writable,
        RawMin = RawMin,
        RawMax = RawMax,
        ScaledMin = ScaledMin,
        ScaledMax = ScaledMax,
        CreatedAt = SqliteTimestampParser.Parse(CreatedAt),
        UpdatedAt = SqliteTimestampParser.Parse(UpdatedAt),
    };
}

/// <summary>Senkronizasyon durumu okuma DTO'su (NULL'a duyarlı, AOT güvenli).</summary>
public sealed class SyncStatusRowDto
{
    public string TableName { get; set; } = string.Empty;
    public string? LastAcknowledgedTimestamp { get; set; }
    public string? LastSyncAttempt { get; set; }
    public bool LastSyncSuccess { get; set; }
}

/// <summary>
/// ISO 8601 ("O" round-trip) metin zaman damgalarını <see cref="DateTimeOffset"/>'a
/// çeviren yardımcı. Invariant kültür + RoundtripKind, AOT/host invariant globalization
/// (DOTNET_SYSTEM_GLOBALIZATION_INVARIANT=1) ile uyumludur.
/// </summary>
public static class SqliteTimestampParser
{
    public static DateTimeOffset Parse(string value)
        => DateTimeOffset.Parse(value, CultureInfo.InvariantCulture, DateTimeStyles.RoundtripKind);

    public static DateTimeOffset? ParseOrDefault(string? value)
        => value is null ? null : Parse(value);
}
