import { apiRequest } from "./httpClient";

export interface FieldCertificateInfo {
  fingerprintSha256: string;
  thumbprint: string;
  subject: string;
  issuer: string;
  notBeforeUtc: string;
  notAfterUtc: string;
  store: string;
  expiryStatus: string;
  daysRemaining: number;
}

export interface ConfigurationTrustedKeyInfo {
  fingerprintSha256: string;
  label: string;
  keySize: number;
  removable: boolean;
  source: string;
}

export interface SecretPosture {
  jwtSecretConfigured: boolean;
  encryptionKeyConfigured: boolean;
  mqttCredentialProvisioned: boolean;
  dataRoutesRequiringPasswords: number;
  dataRoutesMissingPasswords: number;
  configurationSigningPrivateKeyExternallyManaged: boolean;
}

export interface FieldSecuritySnapshot {
  generatedAtUtc: string;
  ready: boolean;
  blockers: string[];
  warnings: string[];
  opcUaCertificates: FieldCertificateInfo[];
  configurationPackageTrustedKeys: ConfigurationTrustedKeyInfo[];
  secrets: SecretPosture;
  secureOpcUaConnections: number;
  insecureOpcUaConnections: number;
  acceptUntrustedCertificatesConfigured: boolean;
}

export interface FieldAdapterReadiness {
  instanceName: string;
  adapterType: string;
  health: string;
  autoStart: boolean;
  lastSuccessfulRead: string | null;
  successfulReadCount: number;
  failedReadCount: number;
}

export interface RecoveryDrillEvidence {
  id: number;
  executedAtUtc: string;
  actor: string;
  backupFile: string;
  backupSha256: string;
  observedRtoSeconds: number;
  restoreVerified: boolean;
  note: string;
}

export interface FieldHardeningSnapshot {
  generatedAtUtc: string;
  ready: boolean;
  blockers: string[];
  warnings: string[];
  databaseHealthy: boolean;
  databaseDetail: string;
  diskFreeBytes: number;
  diskFreePercent: number;
  previousShutdownUnclean: boolean;
  maximumClockDiscontinuitySeconds: number;
  adapters: FieldAdapterReadiness[];
  latestVerifiedBackup: string | null;
  latestVerifiedBackupAtUtc: string | null;
  latestRecoveryDrill: RecoveryDrillEvidence | null;
  pendingRecovery: boolean;
  pendingConfigurationActivation: boolean;
  interruptedConfigurationTransaction: boolean;
}

export interface RetirementDependency {
  kind: string;
  identity: string;
  blocking: boolean;
  detail: string;
}

export interface ManualRetirementAnalysis {
  domain: string;
  identity: string;
  exists: boolean;
  canRetireImmediately: boolean;
  requiresSignedDeployment: boolean;
  analysisToken: string;
  dependencies: RetirementDependency[];
  warnings: string[];
}

export interface ConfigurationRetirementRecord {
  domain: string;
  identity: string;
  retiredAtUtc: string;
  retiredBy: string;
  reason: string;
  replacementId: string | null;
  sourcePackageId: string | null;
}

export const getFieldHardening = () => apiRequest<FieldHardeningSnapshot>("/system/field-readiness");
export const getFieldSecurity = () => apiRequest<FieldSecuritySnapshot>("/admin/security/trust");
export const trustOpcUaCertificate = (fingerprint: string) => apiRequest<FieldCertificateInfo>(`/admin/security/trust/opcua/${encodeURIComponent(fingerprint)}/trust`, { method: "POST", body: "{}" });
export const rejectOpcUaCertificate = (fingerprint: string) => apiRequest<FieldCertificateInfo>(`/admin/security/trust/opcua/${encodeURIComponent(fingerprint)}/reject`, { method: "POST", body: "{}" });
export const trustConfigurationKey = (publicKeyPem: string, label: string) => apiRequest<ConfigurationTrustedKeyInfo>("/admin/security/trust/configuration-keys", { method: "POST", body: JSON.stringify({ publicKeyPem, label }) });
export const removeConfigurationKey = (fingerprint: string) => apiRequest<void>(`/admin/security/trust/configuration-keys/${encodeURIComponent(fingerprint)}`, { method: "DELETE" });

export const analyzeRetirement = (domain: string, identity: string) => apiRequest<ManualRetirementAnalysis>("/admin/retirement/analyze", { method: "POST", body: JSON.stringify({ domain, identity }) });
export const executeRetirement = (input: { domain: string; identity: string; analysisToken: string; reason: string; replacementId?: string | null }) => apiRequest("/admin/retirement/retire", { method: "POST", body: JSON.stringify(input) });
export const getRetirementHistory = () => apiRequest<ConfigurationRetirementRecord[]>("/admin/retirement/history");

export const recordRecoveryDrill = (input: { backupFile: string; observedRtoSeconds: number; restoreVerified: boolean; note: string }) => apiRequest<RecoveryDrillEvidence>("/admin/field-readiness/recovery-drill", { method: "POST", body: JSON.stringify(input) });
