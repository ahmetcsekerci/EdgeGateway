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

export const getConfigurationPackageTrust = () =>
  apiRequest<ConfigurationPackageTrustInfo>("/admin/configuration-packages/trust");

export const listStagedConfigurationPackages = () =>
  apiRequest<StagedConfigurationPackageInfo[]>("/admin/configuration-packages/staged");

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
