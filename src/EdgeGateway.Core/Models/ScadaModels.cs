namespace EdgeGateway.Core.Models;

/// <summary>Ekran tipleri: operatör süreç ekranı veya yönetici panosu.</summary>
public static class LayoutTypes
{
    public const string ScadaProcess = "scada_process";
    public const string ExecutiveDashboard = "executive_dashboard";

    public static bool IsValid(string? value) =>
        value is ScadaProcess or ExecutiveDashboard;
}

/// <summary>Alarm önem dereceleri.</summary>
public static class AlarmSeverities
{
    public const string Info = "Info";
    public const string Warning = "Warning";
    public const string Critical = "Critical";

    public static bool IsValid(string? value) =>
        value is Info or Warning or Critical;

    /// <summary>Sıralama için sayısal ağırlık (yüksek = daha kritik).</summary>
    public static int Rank(string? severity) => severity switch
    {
        Critical => 3,
        Warning => 2,
        Info => 1,
        _ => 0
    };
}

/// <summary>Alarm koşul tipleri (ISA-18.2 tarzı seviye alarmları).</summary>
public static class AlarmTypes
{
    public const string HighHigh = "HighHigh";
    public const string High = "High";
    public const string Low = "Low";
    public const string LowLow = "LowLow";
    public const string DigitalMatch = "DigitalMatch";

    public static bool IsValid(string? value) =>
        value is HighHigh or High or Low or LowLow or DigitalMatch;
}

/// <summary>
/// Alarm yaşam döngüsü durumları.
/// Aktif/temizlenmiş × onaylanmış/onaylanmamış dört durumu kapsar.
/// </summary>
public static class AlarmStates
{
    public const string ActiveUnack = "ActiveUnack";
    public const string ActiveAck = "ActiveAck";
    public const string ClearedUnack = "ClearedUnack";
    public const string ClearedAck = "ClearedAck";

    /// <summary>Alarm hâlâ devam ediyor mu?</summary>
    public static bool IsActive(string? state) =>
        state is ActiveUnack or ActiveAck;

    /// <summary>Operatör onayı bekliyor mu? (Alarm bandında gösterilir.)</summary>
    public static bool IsUnacknowledged(string? state) =>
        state is ActiveUnack or ClearedUnack;
}

/// <summary>
/// Kaydedilmiş bir SCADA süreç ekranı veya yönetici panosu.
/// <see cref="LayoutJson"/> tasarımcı tarafından üretilen widget dizisini taşır;
/// backend içeriği yorumlamaz (şema ön yüzde evrilebilir).
/// </summary>
public sealed class ScadaLayout
{
    /// <summary>GUID (metin).</summary>
    public string Id { get; set; } = string.Empty;

    public string Name { get; set; } = string.Empty;

    /// <summary><see cref="LayoutTypes"/> değerlerinden biri.</summary>
    public string Type { get; set; } = LayoutTypes.ScadaProcess;

    /// <summary>Bu tip için açılışta gösterilecek varsayılan ekran.</summary>
    public bool IsDefault { get; set; }

    /// <summary>Widget dizisi (JSON). Ön yüz tasarımcısı üretir/tüketir.</summary>
    public string LayoutJson { get; set; } = "[]";

    public DateTimeOffset UpdatedAt { get; set; }
}

public static class ScadaLifecycle { public const string Draft="Draft"; public const string Validated="Validated"; public const string Published="Published"; }
public static class ScadaTemplateKinds { public const string Symbol="Symbol"; public const string Faceplate="Faceplate"; }

/// <summary>Stable engineering identity. Runtime configuration is addressed by PublishedRevision only.</summary>
public sealed class ScadaScreen
{
    public string Id { get; set; } = string.Empty; public string Name { get; set; } = string.Empty;
    public string Description { get; set; } = string.Empty; public string Type { get; set; } = LayoutTypes.ScadaProcess;
    public int CanvasWidth { get; set; } = 1920; public int CanvasHeight { get; set; } = 1080;
    public string Lifecycle { get; set; } = ScadaLifecycle.Draft; public int DraftRevision { get; set; } = 1;
    public int? PublishedRevision { get; set; } public DateTimeOffset CreatedAt { get; set; }
    public DateTimeOffset UpdatedAt { get; set; } public DateTimeOffset? PublishedAt { get; set; }
    public string? PublishedBy { get; set; } public string MetadataJson { get; set; } = "{}";
}
public sealed class ScadaScreenRevision
{
    public string ScreenId { get; set; } = string.Empty; public int Revision { get; set; }
    public string Lifecycle { get; set; } = ScadaLifecycle.Draft; public string DocumentJson { get; set; } = "{}";
    public string Fingerprint { get; set; } = string.Empty; public string ChangedBy { get; set; } = string.Empty;
    public string ChangeSummary { get; set; } = string.Empty; public DateTimeOffset ChangedAt { get; set; }
    public int? PreviousPublishedRevision { get; set; }
}
public sealed class ScadaTemplate
{
    public string Id { get; set; } = string.Empty; public string Name { get; set; } = string.Empty;
    public string Kind { get; set; } = ScadaTemplateKinds.Symbol; public int DraftRevision { get; set; } = 1;
    public int? PublishedRevision { get; set; } public string DocumentJson { get; set; } = "{}";
    public DateTimeOffset UpdatedAt { get; set; }
}
public sealed class ScadaTemplateRevision
{
    public string TemplateId { get; set; } = string.Empty; public int Revision { get; set; }
    public string Kind { get; set; } = string.Empty; public string DocumentJson { get; set; } = "{}";
    public string Fingerprint { get; set; } = string.Empty; public string ChangedBy { get; set; } = string.Empty;
    public DateTimeOffset ChangedAt { get; set; }
}
public sealed class ScadaValidationIssue { public string Severity { get; set; }="Error"; public string Code { get; set; }=string.Empty; public string Message { get; set; }=string.Empty; public string? ObjectId { get; set; } }
public sealed class ScadaValidationResult { public bool IsValid => Issues.All(x=>x.Severity!="Error"); public int CandidateRevision { get; set; } public List<ScadaValidationIssue> Issues { get; set; }=[]; }
public sealed class ScadaPackage { public string Format { get; set; }="EdgeGateway.Scada"; public int FormatVersion { get; set; }=1; public string SchemaCompatibility { get; set; }="C6"; public DateTimeOffset ExportedAt { get; set; } public List<ScadaScreen> Screens { get; set; }=[]; public List<ScadaScreenRevision> Revisions { get; set; }=[]; public List<ScadaTemplate> Templates { get; set; }=[]; public List<ScadaTemplateRevision> TemplateRevisions { get; set; }=[]; }
public sealed class ScadaRuntimeScreen { public string Id{get;set;}=string.Empty;public string Name{get;set;}=string.Empty;public string Description{get;set;}=string.Empty;public string Type{get;set;}=LayoutTypes.ScadaProcess;public int CanvasWidth{get;set;}public int CanvasHeight{get;set;}public int PublishedRevision{get;set;}public DateTimeOffset? PublishedAt{get;set;}public string DocumentJson{get;set;}="{}"; }
public sealed class ScadaRuntimeBinding { public string BindingKey{get;set;}=string.Empty;public string? TagId{get;set;}public string? AssetId{get;set;}public string? SemanticRole{get;set;}public bool Resolved{get;set;}public string? Reason{get;set;} }
public sealed class ScadaRuntimeValue { public string BindingKey{get;set;}=string.Empty;public string? TagId{get;set;}public double? Value{get;set;}public int? Quality{get;set;}public string State{get;set;}="Unavailable";public DateTimeOffset? Timestamp{get;set;}public int? StaleAfterMs{get;set;} }
public sealed class ScadaRuntimeSnapshot { public string ScreenId{get;set;}=string.Empty;public int PublishedRevision{get;set;}public DateTimeOffset GeneratedAt{get;set;}public List<ScadaRuntimeBinding> Bindings{get;set;}=[];public List<ScadaRuntimeValue> Values{get;set;}=[]; }

/// <summary>
/// SCADA alarm kuralı: bir etiketi belirli bir eşiğe göre izler.
/// </summary>
public sealed class ScadaAlarmRule
{
    public string Id { get; set; } = string.Empty;

    /// <summary>İzlenen etiketin TagId'si.</summary>
    public string TagId { get; set; } = string.Empty;

    public string Name { get; set; } = string.Empty;
    public string Description { get; set; } = string.Empty;
    public string Message { get; set; } = string.Empty;
    public string? AssetId { get; set; }
    public string? SemanticRole { get; set; }
    public int Priority { get; set; } = 500;
    public bool AcknowledgementRequired { get; set; } = true;
    public bool Latched { get; set; }
    public int ConfigurationVersion { get; set; } = 1;
    public DateTimeOffset? ArchivedAt { get; set; }

    /// <summary><see cref="AlarmSeverities"/>.</summary>
    public string Severity { get; set; } = AlarmSeverities.Warning;

    /// <summary><see cref="AlarmTypes"/>.</summary>
    public string AlarmType { get; set; } = AlarmTypes.High;

    /// <summary>Eşik değeri. DigitalMatch için eşleşecek değer (örn. 1).</summary>
    public double ThresholdValue { get; set; }

    /// <summary>
    /// Ölü bant. Alarmın temizlenmesi için değerin eşiği bu kadar aşması gerekir;
    /// eşik civarında salınan sinyallerde alarm yağmurunu (chattering) engeller.
    /// </summary>
    public double Deadband { get; set; }

    /// <summary>Condition must remain active for this duration before activation.</summary>
    public int DelayOnSeconds { get; set; }

    /// <summary>Return condition must remain stable for this duration before return-to-normal.</summary>
    public int DelayOffSeconds { get; set; }

    public bool IsEnabled { get; set; } = true;

    /// <summary>Tetiklendiğinde e-posta gönderilsin mi?</summary>
    public bool NotifyEmail { get; set; }

    /// <summary>
    /// Tetiklendiğinde otomatik olarak bağlı bir bakım iş emri (work order)
    /// oluşturulsun mu? (Phase 5 — Bakım Merkezi entegrasyonu.)
    /// </summary>
    public bool AutoCreateWorkOrder { get; set; }

    /// <summary>
    /// Bastırma (suppression) bitiş zamanı. null ise bastırma yok.
    /// Bastırma aktifken bu kurala ait alarm olayı tetiklenmez.
    /// Bakım çalışmaları sırasında yanlış alarm yağmurunu önler.
    /// </summary>
    public DateTimeOffset? SuppressUntil { get; set; }

    /// <summary>Bastırma sebebi (denetim izi için).</summary>
    public string? SuppressReason { get; set; }

    /// <summary>
    /// Bastırmayı başlatan doğrulanmış kullanıcı kimliği. Bu değer istemci
    /// gövdesinden değil JWT principal'ından türetilir.
    /// </summary>
    public string? SuppressedBy { get; set; }
    public DateTimeOffset? SuppressedAt { get; set; }
    public string? SuppressionSource { get; set; }

    public DateTimeOffset CreatedAt { get; set; }
    public DateTimeOffset UpdatedAt { get; set; }
}

/// <summary>
/// Tetiklenmiş bir alarm olayı ve yaşam döngüsü durumu.
/// Kural bilgileri (ad, önem, tip) olay anında kopyalanır; kural sonradan
/// değişse veya silinse bile geçmiş kayıt anlamlı kalır.
/// </summary>
public sealed class ScadaAlarmEvent
{
    public long Id { get; set; }

    public string RuleId { get; set; } = string.Empty;
    public string TagId { get; set; } = string.Empty;

    /// <summary>Olay anındaki kural adı (denormalize).</summary>
    public string RuleName { get; set; } = string.Empty;

    public string Severity { get; set; } = AlarmSeverities.Warning;
    public string AlarmType { get; set; } = AlarmTypes.High;

    /// <summary><see cref="AlarmStates"/>.</summary>
    public string State { get; set; } = AlarmStates.ActiveUnack;

    public double ValueAtTrigger { get; set; }
    public double ThresholdValue { get; set; }
    public string MessageSnapshot { get; set; } = string.Empty;
    public string UnitSnapshot { get; set; } = string.Empty;
    public int? QualitySnapshot { get; set; }
    public string? AssetIdSnapshot { get; set; }
    public string? SemanticRoleSnapshot { get; set; }

    public DateTimeOffset TriggeredAt { get; set; }
    public DateTimeOffset? ClearedAt { get; set; }
    public DateTimeOffset? AcknowledgedAt { get; set; }
    public string? AcknowledgedBy { get; set; }

    /// <summary>Zamana bağlı eskalasyon uygulanmış mı?</summary>
    public bool Escalated { get; set; }

    /// <summary>Son eskalasyon tetiklenme zamanı.</summary>
    public DateTimeOffset? EscalatedAt { get; set; }

    /// <summary>Kaç kez eskalasyon tetiklendi (Critical alarm tekrar bildirim).</summary>
    public int EscalationCount { get; set; }

    /// <summary>
    /// Alarm koşulunun yeniden sağlandığı en son zaman.
    /// Titreşimli (chattering) sinyallerde yeni olay oluşturmak yerine
    /// bu alan güncellenir, tekrarlanan e-posta/iş emri önlenir.
    /// </summary>
    public DateTimeOffset LastOccurrenceTime { get; set; }

    /// <summary>
    /// Bu alarm döngüsünde koşulun kaç kez sağlandığı.
    /// ISA-18.2 titreşim bastırma için kullanılır; yalnızca ilk tetiklemede
    /// yan etkiler (e-posta, iş emri) üretilir.
    /// </summary>
    public int OccurrenceCount { get; set; } = 1;

    /// <summary>
    /// Alarm rafa kaldırılmışsa biteceği UTC zaman (null = rafa kaldırılmamış).
    /// Raf süresince yeni alarm tetiklenmez ve mevcut alarm banner'da gösterilmez.
    /// </summary>
    public DateTimeOffset? ShelvedUntil { get; set; }

    /// <summary>Rafa kaldıran kullanıcı / operatör kimliği.</summary>
    public string? ShelvedBy { get; set; }
    public DateTimeOffset? ShelvedAt { get; set; }

    /// <summary>Rafa kaldırma sebebi (denetim için).</summary>
    public string? ShelvedReason { get; set; }
}

/// <summary>
/// SMTP sunucu ayarları (tek satır, Id = 1).
/// Parola diskte şifreli tutulur ve API yanıtlarında ASLA döndürülmez.
/// </summary>
public sealed class SmtpSettings
{
    public string Host { get; set; } = string.Empty;
    public int Port { get; set; } = 587;

    /// <summary>
    /// Eski "SSL kullan" bayrağı. Artık şifreleme davranışı <see cref="EncryptionMode"/>
    /// tarafından belirlenir; bu alan geriye dönük uyumluluk için korunur.
    /// </summary>
    public bool UseSsl { get; set; } = true;

    /// <summary>
    /// Bağlantı şifreleme modu (MailKit <c>SecureSocketOptions</c> eşlemesi):
    /// <c>Auto</c> · <c>StartTls</c> · <c>StartTlsWhenAvailable</c> ·
    /// <c>SslOnConnect</c> · <c>None</c>.
    /// </summary>
    public string EncryptionMode { get; set; } = "Auto";

    /// <summary>
    /// Açıkken sunucu sertifikası doğrulaması atlanır. Kendinden imzalı sertifika
    /// kullanan kurumsal/endüstriyel SMTP relay'leri için gereklidir.
    /// </summary>
    public bool AllowSelfSignedCerts { get; set; }

    /// <summary>
    /// Kimlik doğrulama gereksin mi? Kapalıysa <c>AuthenticateAsync</c> atlanır
    /// (IP beyaz listeli, kimlik doğrulaması reddeden dahili relay'ler için).
    /// </summary>
    public bool RequireAuth { get; set; } = true;

    /// <summary>Bağlan/gönder zaman aşımı (saniye).</summary>
    public int TimeoutSeconds { get; set; } = 10;

    public string Username { get; set; } = string.Empty;

    /// <summary>AES-GCM ile şifrelenmiş parola (base64). API'ye çıkmaz.</summary>
    public string PasswordEncrypted { get; set; } = string.Empty;

    public string FromEmail { get; set; } = string.Empty;
    public string FromName { get; set; } = "EdgeGateway";

    /// <summary>
    /// Alarm e-postalarının gideceği adresler (virgülle ayrılmış).
    /// NOT: Şartnamedeki tabloda yoktu; alıcı olmadan bildirim gönderilemediği
    /// için eklendi.
    /// </summary>
    public string Recipients { get; set; } = string.Empty;

    public bool Enabled { get; set; }
}
