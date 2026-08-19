import { apiRequest } from "./httpClient";

export interface ConfigurationTarget {
  gatewayId: string;
  siteId: string;
  minimumSoftwareVersion: string;
  minimumSchema: number;
  maximumSchema: number;
}

export interface ConfigurationPackage {
  packageId: string;
  version: string;
  target: ConfigurationTarget;
  configurationJson: string;
  configurationSha256: string;
  signature: string;
  siteProfile: string | null;
}

export interface ConfigurationPackageTrustInfo {
  algorithm: string;
  signingKeyFingerprintSha256: string;
  publicKeyPem: string;
}

export interface ConfigurationPackagePreflightReport {
  accepted: boolean;
  packageId: string;
  packageVersion: string;
  targetGatewayId: string;
  targetSiteId: string;
  currentGatewayId: string;
  currentSiteId: string;
  errors: string[];
  warnings: string[];
}

export interface ConfigurationPackageStageResult {
  staged: boolean;
  packageId: string;
  fileName: string | null;
  preflight: ConfigurationPackagePreflightReport;
}

export interface StagedConfigurationPackageInfo {
  packageId: string;
  version: string;
  sha256: string;
  targetGatewayId: string;
  targetSiteId: string;
  stagedAtUtc: string;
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

export interface ConfigurationDomainChange {
  domain: string;
  addedCount: number;
  removedCount: number;
  changedCount: number;
  addedIds: string[];
  removedIds: string[];
  changedIds: string[];
  totalChanges: number;
}

export interface ConfigurationApplyPlan {
  formatVersion: number;
  planId: string;
  packageId: string;
  packageVersion: string;
  packageSha256: string;
  currentConfigurationSha256: string;
  actor: string;
  reason: string;
  plannedAtUtc: string;
  state: string;
  requiresRestart: boolean;
  totalChanges: number;
  preflightWarnings: string[];
  domains: ConfigurationDomainChange[];
}

export interface ConfigurationActivationRequest {
  formatVersion: number;
  requestId: string;
  planId: string;
  packageId: string;
  packageSha256: string;
  baselineSemanticSha256: string;
  actor: string;
  reason: string;
  queuedAtUtc: string;
}

export interface ConfigurationActivationResult {
  formatVersion: number;
  requestId: string;
  planId: string;
  packageId: string;
  succeeded: boolean;
  candidateBackup: string | null;
  candidateSha256: string | null;
  rollbackBackup: string | null;
  error: string | null;
  completedAtUtc: string;
}

export interface ConfigurationActivationStatus {
  phase: string;
  pending: ConfigurationActivationRequest | null;
  lastResult: ConfigurationActivationResult | null;
  detail: string | null;
}

export const getConfigurationPackageTrust = () =>
  apiRequest<ConfigurationPackageTrustInfo>("/admin/configuration-packages/trust");

export const listStagedConfigurationPackages = () =>
  apiRequest<StagedConfigurationPackageInfo[]>("/admin/configuration-packages/staged");

export const listConfigurationRetirements = () =>
  apiRequest<ConfigurationRetirementRecord[]>("/admin/configuration-packages/retirements");

export const preflightConfigurationPackage = (pkg: ConfigurationPackage) =>
  apiRequest<ConfigurationPackagePreflightReport>("/admin/configuration-packages/preflight", {
    method: "POST",
    body: JSON.stringify(pkg),
  });

export const stageConfigurationPackage = (pkg: ConfigurationPackage) =>
  apiRequest<ConfigurationPackageStageResult>("/admin/configuration-packages/stage", {
    method: "POST",
    body: JSON.stringify(pkg),
  });

export const getConfigurationApplyPlan = () =>
  apiRequest<ConfigurationApplyPlan | null>("/admin/configuration-packages/apply-plan");

export const createConfigurationApplyPlan = (packageId: string, reason: string) =>
  apiRequest<ConfigurationApplyPlan>("/admin/configuration-packages/apply-plan", {
    method: "POST",
    body: JSON.stringify({ packageId, reason }),
  });

export const getConfigurationActivationStatus = () =>
  apiRequest<ConfigurationActivationStatus>("/admin/configuration-packages/activation-status");

export const queueConfigurationActivation = (planId: string) =>
  apiRequest<ConfigurationActivationRequest>("/admin/configuration-packages/apply-plan/queue-activation", {
    method: "POST",
    body: JSON.stringify({ planId }),
    timeoutMs: 30_000,
  });
