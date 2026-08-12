namespace EdgeGateway.Core.Models;

/// <summary>
/// Yapılandırılmış bir etiketin (tag) tanımını temsil eder.
/// <c>Tags</c> tablosundaki bir satıra karşılık gelir; kullanıcı tarafından
/// oluşturulur, keşfedilir veya içe aktarılır.
/// </summary>
public class TagDefinition
{
    /// <summary>Optional stable canonical asset relationship.</summary>
    public string? AssetId { get; set; }
    /// <summary>Optional stable field-device relationship.</summary>
    public string? DeviceId { get; set; }
    /// <summary>Extensible operational meaning, independent of protocol address.</summary>
    public string? SemanticRole { get; set; }
    /// <summary>Derived, mutable display/search path. TagId remains identity.</summary>
    public string CanonicalPath { get; set; } = string.Empty;
    public string? ScanClassId { get; set; }
    public string? HistorianPolicyId { get; set; }
    public int? StaleAfterMs { get; set; }
    public string Metadata { get; set; } = "{}";
    public int ConfigurationVersion { get; set; } = 1;
    public string ConfigurationFingerprint { get; set; } = string.Empty;
    /// <summary>Veritabanı tarafından üretilen satır kimliği (opsiyonel).</summary>
    public long? Id { get; set; }

    /// <summary>Etiketin benzersiz tanımlayıcısı (örn. "Silo1.Temp").</summary>
    public string TagId { get; set; } = string.Empty;

    /// <summary>Etiket için insan tarafından okunabilir görünen ad (opsiyonel).</summary>
    public string Name { get; set; } = string.Empty;

    /// <summary>Etiketin açıklaması (opsiyonel).</summary>
    public string Description { get; set; } = string.Empty;

    /// <summary>Etiketin ölçüm birimi (örn. "°C", "bar").</summary>
    public string Unit { get; set; } = string.Empty;

    /// <summary>Etiketin aktif olarak toplanıp toplanmadığı.</summary>
    public bool Enabled { get; set; } = true;

    /// <summary>Protokol düzeyindeki adres bilgisi (örn. "HR40001", "ns=2;s=Silo1.Temp").</summary>
    public string Address { get; set; } = string.Empty;

    /// <summary>Ham veri tipi (örn. "float", "int16", "uint16", "int32", "uint32", "double").</summary>
    public string DataType { get; set; } = "float";

    /// <summary>Verinin okunacağı kaynak adaptör tipi (örn. "ModbusTcp", "OpcUa").</summary>
    public string Protocol { get; set; } = string.Empty;

    /// <summary>Verinin okunacağı adaptör örnek adı (InstanceName ile eşleşir).</summary>
    public string AdapterInstance { get; set; } = string.Empty;

    /// <summary>Tarama aralığı (ms). 0 ise adaptörün varsayılanı kullanılır.</summary>
    public int ScanRateMs { get; set; }

    /// <summary>Deadband eşik değeri (0 ise adaptör/eşik filtresi varsayılanı kullanılır).</summary>
    public double Deadband { get; set; }

    /// <summary>
    /// Bu etiket fiziksel bir cihazdan değil, bir formülden mi türetiliyor?
    /// true ise <see cref="Expression"/> değerlendirilir.
    /// </summary>
    public bool IsCalculated { get; set; }

    /// <summary>
    /// Hesaplanan etiket formülü. Diğer etiketlere "[TagId]" ile atıf yapılır.
    /// Örn: "([ns=3;s=FastUInt1] * 2.5) / 10"
    /// </summary>
    public string Expression { get; set; } = string.Empty;

    /// <summary>
    /// OPC UA AccessLevel karşılığı: etikete kontrol komutu (yazma) gönderilebilir mi?
    /// false ise /api/tags/{id}/write reddedilir.
    /// </summary>
    public bool Writable { get; set; }

    // --- Ölçekleme (raw → engineering) parametreleri (opsiyonel) ---
    /// <summary>Ham (cihaz) değer aralığının alt sınırı.</summary>
    public double? RawMin { get; set; }

    /// <summary>Ham (cihaz) değer aralığının üst sınırı.</summary>
    public double? RawMax { get; set; }

    /// <summary>Ölçeklenmiş (mühendislik) değer aralığının alt sınırı.</summary>
    public double? ScaledMin { get; set; }

    /// <summary>Ölçeklenmiş (mühendislik) değer aralığının üst sınırı.</summary>
    public double? ScaledMax { get; set; }

    /// <summary>Kaydın oluşturulduğu zaman.</summary>
    public DateTimeOffset CreatedAt { get; set; }

    /// <summary>Kaydın son güncellendiği zaman.</summary>
    public DateTimeOffset UpdatedAt { get; set; }
}
