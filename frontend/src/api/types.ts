// =====================================================
// EdgeGateway Frontend — Shared API Type Definitions
// =====================================================

export interface TagValue {
  tagId: string;
  value: number;
  quality: number; // 0=Bad, 1=Uncertain, 192=Good
  timestamp: string;
  sourceTimestamp: string;
}

export interface TagDefinition {
  tagId: string;
  tagName: string;
  description: string;
  dataType: string;
  minValue: number | null;
  maxValue: number | null;
  deadband: number | null;
  deadbandType: string;
  isActive: boolean;
  metadata: Record<string, string> | null;
  createdAt: string;
  updatedAt: string;
}

export interface TagSnapshot {
  tagId: string;
  tagName: string;
  lastValue: number;
  lastQuality: number;
  lastTimestamp: string;
  dataType: string;
}

export interface AdapterStatus {
  instanceName: string;
  adapterType: string;
  health: "Stopped" | "Healthy" | "Degraded" | "Faulted";
  lastSuccessfulRead: string | null;
  successfulReadCount: number;
  failedReadCount: number;
}

export interface GatewayStatus {
  uptime: string;
  tagCount: number;
  sensorCount: number;
  ingestRate: number;
  channelDepth: number;
  channelCapacity: number;
  adapterHealths: AdapterStatus[];
  diskUsagePercent: number;
  memoryUsageMB: number;
  cpuUsagePercent: number;
}

export interface PurgeOptions {
  softRetentionDays: number;
  hardRetentionDays: number;
  maxDiskUsagePercent: number;
  emergencyPurgePercent: number;
  checkpointIntervalHours: number;
  purgeBatchSize: number;
}

export interface RuntimeConfig {
  adapters: AdapterConfiguration[];
  purgeOptions: PurgeOptions;
}

export interface AdapterConfiguration {
  instanceName: string;
  adapterType: string;
  parameters: Record<string, unknown> | null;
  tags: TagDefinition[] | null;
  autoStart: boolean;
}

// =====================================================
// Alarm & Executive Dashboard Types
// =====================================================

export interface AlarmRule {
  id: string;
  tagId: string;
  tagName: string;
  condition: "GreaterThan" | "LessThan" | "Equals" | "NotEquals";
  threshold: number;
  severity: "Info" | "Warning" | "Critical";
  isEnabled: boolean;
  cooldownSeconds: number;
  messageTemplate: string;
  createdAt: string;
  updatedAt: string;
}

export interface AlarmInstance {
  id: string;
  ruleId: string;
  tagId: string;
  tagName: string;
  condition: string;
  threshold: number;
  severity: "Info" | "Warning" | "Critical";
  triggeredValue: number;
  message: string;
  isActive: boolean;
  isAcknowledged: boolean;
  triggeredAt: string;
  clearedAt: string | null;
  acknowledgedAt: string | null;
}

export interface AcknowledgeRequest {
  alarmIds: string[];
}

export interface AlarmSummary {
  totalActive: number;
  critical: number;
  warning: number;
  info: number;
  recentAlarms: AlarmInstance[];
}

export interface OeeSnapshot {
  availability: number;
  performance: number;
  quality: number;
  oeePercent: number;
  targetOee: number;
  runningTimeMin: number;
  downtimeMin: number;
  goodParts: number;
  totalParts: number;
}

export interface EnergySnapshot {
  totalKwh: number;
  peakKw: number;
  costEstimate: number;
  co2Kg: number;
  trendPercent: number;
}

// =====================================================
// Auth Types
// =====================================================

export interface LoginRequest {
  username: string;
  password: string;
}

export interface LoginResponse {
  token: string;
  expiresAt: string;
  tokenType: string;
}

// =====================================================
// Dashboard Summary
// =====================================================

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
// Backup & Restore Types
// =====================================================

export interface BackupInfo {
  fileName: string;
  createdAt: string;
  sizeBytes: number;
}

export interface BackupResult {
  fileName: string;
  sizeBytes: number;
}

export interface RetentionConfig {
  retentionDays: number;
  diskPath: string;
}

// =====================================================
// Discovery Types
// =====================================================

export interface DiscoveryRequest {
  adapterType: string;
  connectionString?: string;
}

export interface DiscoveryProgress {
  isScanning: boolean;
  tagsDiscovered: number;
  totalScanned: number;
  errors: number;
  currentAddress?: string;
  startedAt?: string;
  completedAt?: string;
  errorMessage?: string;
}

export interface DiscoveryResponse {
  tags: TagDefinition[];
  progress: DiscoveryProgress;
}
