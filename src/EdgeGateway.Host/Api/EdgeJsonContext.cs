using System.Text.Json.Serialization;
using EdgeGateway.Core.Abstractions;
using EdgeGateway.Core.Models;
using EdgeGateway.Host.Config;
using EdgeGateway.Host.Ai;
using EdgeGateway.Host.Scada;
using EdgeGateway.Host.HighAvailability;
using EdgeGateway.Host.Reporting;
using EdgeGateway.Host.Workers;

namespace EdgeGateway.Host.Api;

/// <summary>
/// Native AOT uyumlu JSON serileştirme için source-generated bağlam.
/// Minimal API gövde/yanıt serileştirmesinde reflection yerine bu bağlam kullanılır.
///
/// ÖNEMLİ: Bir uç noktanın döndürdüğü/aldığı HER somut tip burada kayıtlı olmalıdır.
/// Eksik tip, Native AOT yayınında çalışma zamanında NotSupportedException'a yol açar
/// (JIT/geliştirme derlemesinde reflection'a düştüğü için fark edilmez).
/// IReadOnlyList&lt;T&gt; gibi arayüz tipleri desteklenmez — somut List&lt;T&gt; kullanın.
/// </summary>
// --- Etiketler ---
[JsonSerializable(typeof(TagDefinition))]
[JsonSerializable(typeof(List<TagDefinition>))]
[JsonSerializable(typeof(ScanClass))]
[JsonSerializable(typeof(List<ScanClass>))]
[JsonSerializable(typeof(HistorianPolicy))]
[JsonSerializable(typeof(List<HistorianPolicy>))]
[JsonSerializable(typeof(TagChangePlan))]
[JsonSerializable(typeof(TagChangeItem))]
[JsonSerializable(typeof(List<TagChangeItem>))]
[JsonSerializable(typeof(TagFieldDiff))]
[JsonSerializable(typeof(List<TagFieldDiff>))]
[JsonSerializable(typeof(TagBulkPatch))]
[JsonSerializable(typeof(TagEngineeringApplyRequest))]
[JsonSerializable(typeof(TagImpactAnalysis))]
[JsonSerializable(typeof(TagDependency))]
[JsonSerializable(typeof(List<TagDependency>))]
[JsonSerializable(typeof(TemplateInstantiationRequest))]
[JsonSerializable(typeof(TagPage))]
[JsonSerializable(typeof(ImportTagsRequest))]
[JsonSerializable(typeof(ImportResultResponse))]
[JsonSerializable(typeof(DiscoveryImportError))]
[JsonSerializable(typeof(BulkDeleteTagsRequest))]
[JsonSerializable(typeof(BulkDeleteResponse))]
[JsonSerializable(typeof(BulkUpdateTagsRequest))]
[JsonSerializable(typeof(BulkUpdateResponse))]
[JsonSerializable(typeof(Site))]
[JsonSerializable(typeof(List<Site>))]
[JsonSerializable(typeof(IndustrialAsset))]
[JsonSerializable(typeof(List<IndustrialAsset>))]
[JsonSerializable(typeof(IndustrialDevice))]
[JsonSerializable(typeof(List<IndustrialDevice>))]
[JsonSerializable(typeof(AssetTemplate))]
[JsonSerializable(typeof(List<AssetTemplate>))]
[JsonSerializable(typeof(AssetTemplateRole))]
[JsonSerializable(typeof(List<AssetTemplateRole>))]
[JsonSerializable(typeof(AssetTemplateValidation))]
[JsonSerializable(typeof(AssetLiveTag))]
[JsonSerializable(typeof(List<AssetLiveTag>))]
[JsonSerializable(typeof(AssetOperationalDetail))]
[JsonSerializable(typeof(EdgeGateway.Host.Assets.MoveAssetRequest))]

// --- Keşif ---
[JsonSerializable(typeof(DiscoveryRequest))]
[JsonSerializable(typeof(DiscoveryResponse))]
[JsonSerializable(typeof(DiscoveryProgress))]

// --- İzleme / durum ---
[JsonSerializable(typeof(TagSnapshot))]
[JsonSerializable(typeof(List<TagSnapshot>))]
[JsonSerializable(typeof(DataPoint))]
[JsonSerializable(typeof(List<DataPoint>))]
[JsonSerializable(typeof(GatewayStatus))]
[JsonSerializable(typeof(AdapterStatus))]
[JsonSerializable(typeof(List<AdapterStatus>))]
[JsonSerializable(typeof(DiagnosticsSnapshot))]
[JsonSerializable(typeof(QueueDiagnostics))]
[JsonSerializable(typeof(DatabaseDiagnostics))]
[JsonSerializable(typeof(ProcessDiagnostics))]
[JsonSerializable(typeof(SignalRDiagnostics))]
[JsonSerializable(typeof(AdapterDiagnostic))]
[JsonSerializable(typeof(List<AdapterDiagnostic>))]
[JsonSerializable(typeof(HighAvailabilityDiagnostics))]
[JsonSerializable(typeof(HaStatusResponse))]
[JsonSerializable(typeof(MetricReport))]

// --- Scheduled PDF/Excel reporting ---
[JsonSerializable(typeof(ReportScheduleRequest))]
[JsonSerializable(typeof(ReportGenerateRequest))]
[JsonSerializable(typeof(ReportScheduleDto))]
[JsonSerializable(typeof(List<ReportScheduleDto>))]
[JsonSerializable(typeof(ReportLogDto))]
[JsonSerializable(typeof(List<ReportLogDto>))]
[JsonSerializable(typeof(ReportValidationErrorResponse))]
[JsonSerializable(typeof(List<string>))]

// --- Adaptör sağlama & tanılama (Phase 2) ---
[JsonSerializable(typeof(EdgeGateway.Host.Adapters.AdapterTestRequest))]
[JsonSerializable(typeof(EdgeGateway.Host.Adapters.AdapterTestResult))]
[JsonSerializable(typeof(EdgeGateway.Host.Adapters.AdapterApplyResult))]
[JsonSerializable(typeof(EdgeGateway.Host.Adapters.AdapterReconnectResult))]
[JsonSerializable(typeof(EdgeGateway.Host.Adapters.CommissioningReport))]
[JsonSerializable(typeof(EdgeGateway.Host.Adapters.CommissioningCheck))]
[JsonSerializable(typeof(List<EdgeGateway.Host.Adapters.CommissioningCheck>))]

// --- Çok-cihazlı adaptör örnekleri (multi-instance) ---
[JsonSerializable(typeof(AdapterInstanceRecord))]
[JsonSerializable(typeof(EdgeGateway.Host.Adapters.AdapterInstanceStatus))]
[JsonSerializable(typeof(System.Collections.Generic.List<EdgeGateway.Host.Adapters.AdapterInstanceStatus>))]

// --- Cihaz keşif motoru (discover-devices) ---
[JsonSerializable(typeof(EdgeGateway.Host.Adapters.DeviceDiscoveryRequest))]
[JsonSerializable(typeof(EdgeGateway.Host.Adapters.DiscoveredDevice))]
[JsonSerializable(typeof(EdgeGateway.Host.Adapters.DeviceDiscoveryResult))]
[JsonSerializable(typeof(SyncStatusRecord))]
[JsonSerializable(typeof(SyncHealthSnapshot))]
[JsonSerializable(typeof(SensorRecord))]
[JsonSerializable(typeof(DataRoute))]
[JsonSerializable(typeof(List<DataRoute>))]
[JsonSerializable(typeof(DataRouteHealth))]
[JsonSerializable(typeof(EdgeGateway.Host.Connectivity.DataRouteTestResult))]

// --- Yapılandırma ---
[JsonSerializable(typeof(RuntimeConfig))]
[JsonSerializable(typeof(PurgeConfigDto))]
[JsonSerializable(typeof(DemoModeDto))]
[JsonSerializable(typeof(DeadbandDto))]
[JsonSerializable(typeof(RetentionDto))]

// --- Alarmlar ---
[JsonSerializable(typeof(AlarmRule))]
[JsonSerializable(typeof(List<AlarmRule>))]
[JsonSerializable(typeof(AlarmInstance))]
[JsonSerializable(typeof(List<AlarmInstance>))]
[JsonSerializable(typeof(AlarmSummary))]
[JsonSerializable(typeof(AcknowledgeRequest))]
[JsonSerializable(typeof(BulkAcknowledgeRequest))]
[JsonSerializable(typeof(AlarmClearedDto))]

// --- KPI / yönetici panosu ---
[JsonSerializable(typeof(OeeSnapshot))]
[JsonSerializable(typeof(OeeShiftSnapshot))]
[JsonSerializable(typeof(List<OeeShiftSnapshot>))]
[JsonSerializable(typeof(DowntimeParetoItem))]
[JsonSerializable(typeof(List<DowntimeParetoItem>))]
[JsonSerializable(typeof(OeeDashboardSnapshot))]
[JsonSerializable(typeof(EnergySnapshot))]
[JsonSerializable(typeof(DashboardSummaryResponse))]

// --- Kimlik doğrulama ---
[JsonSerializable(typeof(LoginRequest))]
[JsonSerializable(typeof(LoginResponse))]
[JsonSerializable(typeof(DemoCredentialsResponse))]

// --- Kullanıcı yönetimi ---
[JsonSerializable(typeof(UserDto))]
[JsonSerializable(typeof(List<UserDto>))]
[JsonSerializable(typeof(OrgChartNode))]
[JsonSerializable(typeof(List<OrgChartNode>))]
[JsonSerializable(typeof(CreateUserRequest))]
[JsonSerializable(typeof(UpdateUserRequest))]
[JsonSerializable(typeof(ResetPasswordRequest))]
[JsonSerializable(typeof(MessageResponse))]

// --- Bakım iş emirleri (work orders) ---
[JsonSerializable(typeof(WorkOrder))]
[JsonSerializable(typeof(List<WorkOrder>))]
[JsonSerializable(typeof(WorkOrderHistory))]
[JsonSerializable(typeof(List<WorkOrderHistory>))]
[JsonSerializable(typeof(EdgeGateway.Host.Maintenance.CreateWorkOrderRequest))]
[JsonSerializable(typeof(EdgeGateway.Host.Maintenance.UpdateWorkOrderRequest))]
[JsonSerializable(typeof(EdgeGateway.Host.Maintenance.ApprovalActionRequest))]
[JsonSerializable(typeof(EdgeGateway.Host.Maintenance.ApprovalSettingsDto))]
[JsonSerializable(typeof(EdgeGateway.Host.Maintenance.WorkOrderChangeEvent))]
[JsonSerializable(typeof(EdgeGateway.Host.Maintenance.AssigneeDto))]
[JsonSerializable(typeof(List<EdgeGateway.Host.Maintenance.AssigneeDto>))]

// --- Bildirimler ---
[JsonSerializable(typeof(Notification))]
[JsonSerializable(typeof(List<Notification>))]
[JsonSerializable(typeof(EdgeGateway.Host.Notifications.UnreadCountDto))]

// --- Yedekleme / geri yükleme ---
[JsonSerializable(typeof(RestoreRequest))]
[JsonSerializable(typeof(BackupResponse))]
[JsonSerializable(typeof(BackupInfo))]
[JsonSerializable(typeof(List<BackupInfo>))]
[JsonSerializable(typeof(BackupInfo[]))]
[JsonSerializable(typeof(RestoreResponse))]

// --- Canlı telemetri (SignalR) ---
[JsonSerializable(typeof(TagValueDto))]
[JsonSerializable(typeof(List<TagValueDto>))]

// --- SCADA / HMI ---
[JsonSerializable(typeof(ScadaLayout))]
[JsonSerializable(typeof(List<ScadaLayout>))]
[JsonSerializable(typeof(ScadaScreen))]
[JsonSerializable(typeof(List<ScadaScreen>))]
[JsonSerializable(typeof(ScadaScreenRevision))]
[JsonSerializable(typeof(List<ScadaScreenRevision>))]
[JsonSerializable(typeof(ScadaTemplate))]
[JsonSerializable(typeof(List<ScadaTemplate>))]
[JsonSerializable(typeof(ScadaTemplateRevision))]
[JsonSerializable(typeof(ScadaValidationResult))]
[JsonSerializable(typeof(ScadaValidationIssue))]
[JsonSerializable(typeof(List<ScadaValidationIssue>))]
[JsonSerializable(typeof(ScadaPackage))]
[JsonSerializable(typeof(EdgeGateway.Host.Scada.ScadaDraftRequest))]
[JsonSerializable(typeof(EdgeGateway.Host.Scada.ScadaPublishRequest))]
[JsonSerializable(typeof(EdgeGateway.Host.Scada.ScadaImportRequest))]
[JsonSerializable(typeof(ScadaRuntimeScreen))]
[JsonSerializable(typeof(ScadaRuntimeSnapshot))]
[JsonSerializable(typeof(ScadaRuntimeBinding))]
[JsonSerializable(typeof(List<ScadaRuntimeBinding>))]
[JsonSerializable(typeof(ScadaRuntimeValue))]
[JsonSerializable(typeof(List<ScadaRuntimeValue>))]
[JsonSerializable(typeof(ScadaAlarmRule))]
[JsonSerializable(typeof(List<ScadaAlarmRule>))]
[JsonSerializable(typeof(ScadaAlarmEvent))]
[JsonSerializable(typeof(List<ScadaAlarmEvent>))]
[JsonSerializable(typeof(AckRequest))]
[JsonSerializable(typeof(AckAllResponse))]
[JsonSerializable(typeof(SmtpSettingsDto))]
[JsonSerializable(typeof(EdgeGateway.Host.Scada.SmtpSendResult))]
[JsonSerializable(typeof(EdgeGateway.Host.Scada.TrendSeries))]
[JsonSerializable(typeof(EdgeGateway.Host.Scada.TrendResponse))]
[JsonSerializable(typeof(EdgeGateway.Host.Scada.AggregateBucket))]
[JsonSerializable(typeof(EdgeGateway.Host.Scada.AggregateSeries))]
[JsonSerializable(typeof(EdgeGateway.Host.Scada.AggregateResponse))]

// --- Kontrol / hesaplanan etiket / kiosk ---
[JsonSerializable(typeof(TagWriteRequest))]
[JsonSerializable(typeof(TagWriteResult))]
[JsonSerializable(typeof(SboSelectResponse))]
[JsonSerializable(typeof(TagWriteLog))]
[JsonSerializable(typeof(List<TagWriteLog>))]
[JsonSerializable(typeof(TagWriteNotification))]
[JsonSerializable(typeof(ExpressionRequest))]
[JsonSerializable(typeof(ExpressionTestResult))]
[JsonSerializable(typeof(TagInputValue))]
[JsonSerializable(typeof(List<TagInputValue>))]
[JsonSerializable(typeof(KioskConfig))]
[JsonSerializable(typeof(List<KioskConfig>))]

// --- AI düzen üretimi ---
[JsonSerializable(typeof(AiGenerateRequest))]
[JsonSerializable(typeof(AiGenerateResponse))]
[JsonSerializable(typeof(AiPage))]
[JsonSerializable(typeof(List<AiPage>))]
[JsonSerializable(typeof(AiWidget))]
[JsonSerializable(typeof(List<AiWidget>))]
[JsonSerializable(typeof(AiStatusResponse))]
[JsonSerializable(typeof(EdgeGateway.Host.Ai.AnomalyAnalyzeRequest))]
[JsonSerializable(typeof(EdgeGateway.Host.Ai.AnomalyAnalysis))]
[JsonSerializable(typeof(EdgeGateway.Host.Ai.AnomalyPoint))]
[JsonSerializable(typeof(System.Collections.Generic.List<EdgeGateway.Host.Ai.AnomalyPoint>))]

// --- Genel ---
[JsonSerializable(typeof(HealthResponse))]
[JsonSerializable(typeof(ErrorResponse))]
[JsonSerializable(typeof(int))]
[JsonSerializable(typeof(long))]
[JsonSerializable(typeof(string))]
public sealed partial class EdgeJsonContext : JsonSerializerContext;
