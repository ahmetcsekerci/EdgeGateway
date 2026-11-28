// =====================================================
// EdgeGateway Frontend — Shared API Type Definitions
//
// Bu dosya C# modellerinin BİREBİR karşılığıdır. ASP.NET Core varsayılan
// camelCase JSON adlandırmasını kullanır; alan adları buna göre yazılmıştır.
// Kaynak: src/EdgeGateway.Core/Models/*.cs ve src/EdgeGateway.Host/Api/ApiEndpoints.cs
// =====================================================

/** Veri kalitesi — C# EdgeGateway.Core.Models.Quality ile aynı sayısal değerler. */
export const Quality = {
  Good: 0,
  Uncertain: 1,
  Bad: 2,
} as const;

export function qualityLabel(q: number): { label: string; color: string } {
  if (q === Quality.Good) return { label: "Good", color: "text-green-400" };
  if (q === Quality.Uncertain)
    return { label: "Uncertain", color: "text-yellow-400" };
  return { label: "Bad", color: "text-red-400" };
}

/** SignalR üzerinden gelen canlı etiket değeri (TagValueDto). */
export interface TagValue {
  tagId: string;
  value: number;
  /** 0=Good, 1=Uncertain, 2=Bad */
  quality: number;
  /** Ağ geçidinin değeri işlediği an (ISO-8601). */
  timestamp: string;
  /** Kaynak cihazın bildirdiği zaman damgası (ISO-8601). */
  sourceTimestamp: string;
}

/** Yapılandırılmış etiket tanımı — C# TagDefinition. */
export interface TagDefinition {
  assetId?: string | null;
  deviceId?: string | null;
  semanticRole?: string | null;
  canonicalPath?: string;
  scanClassId?: string | null;
  historianPolicyId?: string | null;
  staleAfterMs?: number | null;
  metadata?: string;
  configurationVersion?: number;
  configurationFingerprint?: string;
  id?: number | null;
  tagId: string;
  name: string;
  description: string;
  unit: string;
  enabled: boolean;
  /** Protokol adresi (örn. "ns=3;s=FastUInt1", "40001"). */
  address: string;
  dataType: string;
  /** "opcua" | "modbus" | "mqtt" */
  protocol: string;
  /** Hedef adaptör örnek adı (örn. "opcua-primary"). */
  adapterInstance: string;
  scanRateMs: number;
  deadband: number;

  /** Değeri fiziksel cihazdan değil formülden türetilir. */
  isCalculated: boolean;

  /** Hesaplanan etiket formülü; diğer etiketlere "[TagId]" ile atıf yapar. */
  expression: string;

  /** OPC UA AccessLevel: kontrol komutu (yazma) kabul eder mi? */
  writable: boolean;

  // Ölçekleme (raw → engineering) parametreleri (opsiyonel).
  rawMin?: number | null;
  rawMax?: number | null;
  scaledMin?: number | null;
  scaledMax?: number | null;

  createdAt?: string;
  updatedAt?: string;
}

/** Bir etiketin son bilinen durumu — C# TagSnapshot. */
export interface TagSnapshot {
  id?: number | null;
  tagId: string;
  name: string;
  unit: string;
  value: number | null;
  timestamp: string | null;
  quality: number;
  isConfigured: boolean;
  enabled: boolean;
}

/** Tek bir protokol adaptörünün canlı sağlığı — C# AdapterStatus. */
export interface AdapterStatus {
  instanceName: string;
  adapterType: string;
  health: "Stopped" | "Healthy" | "Degraded" | "Faulted";
  lastSuccessfulRead: string | null;
  successfulReadCount: number;
  failedReadCount: number;
  subscribedTags: number;
}

/** Ağ geçidi genel durumu — C# GatewayStatus. */
export interface GatewayStatus {
  sensorDataCount: number;
  configuredTags: number;
  enabledTags: number;
  pendingChannelItems: number;
  channelCapacity: number;
  diskUsagePercent: number;
  lastPurgeRun: string | null;
  lastPurgeDeletedRows: number;
  lastPurgeRule: string;
  lastSyncAttempt: string | null;
  lastSyncSuccess: boolean;
  /** "dd.hh:mm:ss" biçiminde ayakta kalma süresi. */
  uptime: string;
  /** Saniyede işlenen değer sayısı. */
  ingestRate: number;
  // --- Süreç sağlığı (System Diagnostics) ---
  /** Barındıran sürecin CPU kullanımı (%), tüm çekirdeklere göre normalize. */
  cpuUsagePercent: number;
  /** Süreç çalışma kümesi (fiziksel RAM), bayt. */
  workingSetBytes: number;
  /** .NET yönetilen yığın boyutu, bayt. */
  managedMemoryBytes: number;
  /** Aktif iş parçacığı sayısı. */
  threadCount: number;
  /** Süreç başından beri 2. nesil GC sayısı. */
  gen2Collections: number;
  /** Şu anda bağlı canlı SignalR istemcisi sayısı. */
  activeConnections: number;
  adapterHealths: AdapterStatus[];
}

/** Zaman serisi noktası — C# DataPoint. */
export interface DataPoint {
  timestamp: string;
  value: number;
}

// =====================================================
// Yapılandırma
// =====================================================

/** Çalışma zamanı yapılandırması — C# RuntimeConfig. */
export interface RuntimeConfig {
  demoMode?: boolean;
  deadband: number;
  mqttHost: string;
  mqttPort: number;
  mqttTopic: string;
  // MQTT ek kimlik/istemci ayarları (Phase 2).
  mqttClientId?: string;
  mqttUsername?: string;
  mqttPassword?: string;
  mqttUseTls?: boolean;
  mqttCaCertificatePath?: string;
  mqttClientCertificatePath?: string;
  mqttClientCertificatePassword?: string;
  mqttTlsTargetHost?: string;
  mqttCheckCertificateRevocation?: boolean;
  // Modbus TCP adaptörü (Phase 2 — düzenlenebilir sağlama).
  modbusHost?: string;
  modbusPort?: number;
  modbusUnitId?: number;
  modbusPollIntervalMs?: number;
  modbusEnabled?: boolean;
  // OPC UA adaptörü (Phase 2).
  opcUaEndpoint?: string;
  opcUaSecurityPolicy?: string;
  opcUaAuthMode?: string;
  purgeCheckInterval: string;
  purgeDiskPath: string;
  purgeMaxAgeDays: number;
  // İş emri onay motoru (Phase 5 refinement).
  enableWorkOrderApproval?: boolean;
  approvalStructure?: string;
  approvalRoles?: string;
  // Diğer sunucu alanları çalışma zamanında korunur.
  [key: string]: unknown;
}

/** Veri saklama (purge) ayarları — C# PurgeConfigDto. */
export interface PurgeConfig {
  /** "hh:mm:ss" */
  checkInterval: string;
  diskPath: string;
  maxAgeDays: number;
}

/** Veri saklama süresi — C# RetentionDto. */
export interface RetentionConfig {
  retentionDays: number;
  diskPath: string;
}

// =====================================================
// Alarmlar
// =====================================================

/** 0=Info, 1=Warning, 2=Critical */
export const Severity = {
  Info: 0,
  Warning: 1,
  Critical: 2,
} as const;

export function severityLabel(s: number): "Info" | "Warning" | "Critical" {
  if (s >= Severity.Critical) return "Critical";
  if (s === Severity.Warning) return "Warning";
  return "Info";
}

/** Alarm kuralı — C# AlarmRule. */
export interface AlarmRule {
  id: number;
  tagId: string;
  name: string;
  /** "Threshold" | "RateOfChange" | "State" */
  conditionType: string;
  /** "GreaterThan" | "LessThan" | "Equals" | "NotEquals" */
  operator: string;
  threshold: number;
  hysteresis: number;
  delaySeconds: number;
  /** 0=Info, 1=Warning, 2=Critical */
  severity: number;
  enabled: boolean;
  description: string;
  createdAt?: string;
  updatedAt?: string;
}

/** Tetiklenmiş alarm — C# AlarmInstance. */
export interface AlarmInstance {
  id: number;
  ruleId: number;
  tagId: string;
  ruleName: string;
  /** 0=Info, 1=Warning, 2=Critical */
  severity: number;
  /** "Active" | "Acknowledged" | "Cleared" */
  state: string;
  triggerValue: number;
  thresholdValue: number;
  occurredAt: string;
  acknowledgedAt: string | null;
  acknowledgedBy: string | null;
  clearedAt: string | null;
}

/** Alarm özeti — C# AlarmSummary. */
export interface AlarmSummary {
  criticalActive: number;
  warningActive: number;
  infoActive: number;
  totalToday: number;
  unacknowledged: number;
}

// =====================================================
// KPI / Yönetici panosu
// =====================================================

/** OEE anlık görüntüsü — C# OeeSnapshot. */
export interface OeeSnapshot {
  oeePercent: number;
  availabilityPercent: number;
  performancePercent: number;
  qualityPercent: number;
  plannedProductionMinutes: number;
  evaluatedProductionMinutes: number;
  actualRunMinutes: number;
  unknownStateMinutes: number;
  dataCoveragePercent: number;
  downtimeMinutes: number;
  downtimeBreakdown: Record<string, number>;
  totalPartsProduced: number;
  defectiveParts: number;
  idealCycleTimeSeconds: number;
  windowStartUtc: string;
  windowEndUtc: string;
  calculatedAtUtc: string;
  dataWarnings: string[];
}

/** Enerji anlık görüntüsü — C# EnergySnapshot. */
export interface EnergySnapshot {
  totalEnergyKwh: number;
  instantPowerKw: number;
  peakPowerKw: number;
  averagePowerKw: number;
  estimatedDailyCost: number;
  estimatedMonthlyCost: number;
  costPerKwh: number;
  meterReadingTotal: number;
  windowStartUtc: string;
  windowEndUtc: string;
  calculatedAtUtc: string;
}

/** Özel pano özeti — C# DashboardSummaryResponse. */
export interface DashboardSummary {
  gatewayHealth: string;
  activeTags: number;
  totalRecords: number;
  channelQueueSize: number;
  activeAlarmsCritical: number;
  activeAlarmsWarning: number;
  totalAlarmsToday: number;
  diskUsagePercent: number;
  uptime: number;
}

// =====================================================
// Kimlik doğrulama
// =====================================================

export interface LoginRequest {
  username: string;
  password: string;
}

/** C# LoginResponse. */
export interface LoginResponse {
  token: string;
  expiresAt: string;
  tokenType: string;
}

// =====================================================
// Yedekleme & geri yükleme
// =====================================================

/** C# BackupInfo. */
export interface BackupInfo {
  fileName: string;
  sizeBytes: number;
  createdAt: string;
}

/** C# BackupResponse. */
export interface BackupResult {
  fileName: string;
  path: string;
  sizeBytes: number;
  createdAt: string;
}

// =====================================================
// Etiket keşfi
// =====================================================

export interface DiscoveryRequest {
  adapterInstanceId: string;
}

/** C# DiscoveryProgress. */
export interface DiscoveryProgress {
  isScanning: boolean;
  tagsDiscovered: number;
  totalScanned: number;
  errors: number;
  currentAddress?: string | null;
  startedAt?: string | null;
  completedAt?: string | null;
  errorMessage?: string | null;
}

/** C# DiscoveryResponse. */
export interface DiscoveryResponse {
  tags: TagDefinition[];
  progress: DiscoveryProgress;
}

/** C# ImportResultResponse. */
export interface ImportResult {
  imported: number;
  subscribed: number;
  error?: string;
  stage?: "validation" | "persistence" | "subscription" | "telemetry";
}

// =====================================================
// Phase 3 — Reports, OEE dashboard, and diagnostics
// =====================================================

export type ReportType =
  | "DailyProductionSummary"
  | "ShiftPerformance"
  | "OeeDowntime";

export type ReportFormat = "Pdf" | "Excel";

export interface ReportSchedule {
  id: string;
  name: string;
  reportType: ReportType;
  cronExpression: string;
  timeZoneId: string;
  formats: ReportFormat[];
  recipients: string[];
  windowHours: number;
  enabled: boolean;
  nextRunAtUtc: string | null;
  lastRunAtUtc: string | null;
  createdAtUtc: string;
  updatedAtUtc: string;
}

export interface ReportScheduleInput {
  name: string;
  reportType: ReportType;
  cronExpression: string;
  timeZoneId: string;
  formats: ReportFormat[];
  recipients: string[];
  windowHours: number;
  enabled: boolean;
}

export interface ReportGenerationLog {
  id: string;
  scheduleId: string | null;
  reportType: ReportType;
  formats: ReportFormat[];
  availableFormats: ReportFormat[];
  windowHours: number;
  recipients: string[];
  status: string;
  startedAtUtc: string;
  completedAtUtc: string | null;
  errorMessage: string | null;
  emailSuccess: boolean | null;
  emailMessage: string | null;
  durationMs: number;
  /** Compatibility fields from the public Phase 3 contract. */
  pdfFileName?: string | null;
  excelFileName?: string | null;
  emailStatus?: string | null;
  emailRecipients?: string[];
}

export interface GenerateReportRequest {
  reportType: ReportType;
  formats: ReportFormat[];
  windowHours: number;
  recipients: string[];
}

export interface ReportArtifactDownload {
  blob: Blob;
  fileName: string;
}

export interface OeeDowntimeParetoItem {
  reason: string;
  minutes: number;
  percentage: number;
}

export interface OeeShiftComparison {
  shiftName: string;
  startUtc: string;
  endUtc: string;
  oeePercent: number;
  availabilityPercent: number;
  performancePercent: number;
  qualityPercent: number;
  plannedProductionMinutes: number;
  evaluatedProductionMinutes: number;
  unknownStateMinutes: number;
  dataCoveragePercent: number;
  totalPartsProduced: number;
  defectiveParts: number;
  downtimeMinutes: number;
}

export interface OeeDashboardResponse {
  current: OeeSnapshot;
  downtimePareto: OeeDowntimeParetoItem[];
  shifts: OeeShiftComparison[];
  usesConfiguredShiftSchedule: boolean;
  siteTimeZone: string;
}

export interface DiagnosticsQueue {
  depth: number;
  capacity: number;
  utilizationPercent: number;
  totalProcessed: number;
  ingestionRatePerSecond: number;
}

export interface DiagnosticsDatabase {
  path: string;
  mainFileBytes: number;
  walFileBytes: number;
  sharedMemoryFileBytes: number;
  totalFileBytes: number;
  sensorDataRows: number;
}

export interface DiagnosticsProcess {
  cpuUsagePercent: number;
  workingSetBytes: number;
  managedMemoryBytes: number;
  threadCount: number;
  gen2Collections: number;
}

export interface DiagnosticsAdapterState {
  instanceName: string;
  adapterType: string;
  health: string;
  connected: boolean;
  lastSuccessfulReadUtc: string | null;
  successfulReadCount: number;
  failedReadCount: number;
}

export interface DiagnosticsHighAvailability {
  enabled: boolean;
  ready: boolean;
  isLeader: boolean;
  role: string;
  instanceId: string;
  leaderInstanceId: string | null;
  epoch: number;
  leaseExpiresAtUtc: string | null;
  lastHeartbeatAtUtc: string | null;
  lastRoleChangeAtUtc: string | null;
  lastReplicationAtUtc: string | null;
  lastReplicatedBytes: number;
  lastReplicationError: string | null;
}

/** Exact response contract for GET /api/diagnostics. */
export interface DiagnosticsSnapshot {
  collectedAtUtc: string;
  uptime: string;
  queue: DiagnosticsQueue;
  database: DiagnosticsDatabase;
  process: DiagnosticsProcess;
  signalR: { activeClients: number };
  activeAlarmCount: number;
  adapters: DiagnosticsAdapterState[];
  highAvailability: DiagnosticsHighAvailability;
}
