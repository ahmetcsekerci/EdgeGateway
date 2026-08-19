import { lazy, Suspense, useEffect, type ReactNode } from "react";
import { Routes, Route, Navigate, useLocation, Link } from "react-router-dom";
import { ShieldAlert } from "lucide-react";
import AppLayout from "./layouts/AppLayout";
import ExecutiveLayout from "./layouts/ExecutiveLayout";
import PageFallback from "./components/PageFallback";
import LoginPage from "./pages/LoginPage";
import { useAuth, type RbacRole } from "./auth/AuthContext";
import { LAYOUT_TYPES } from "./api/scada";
import { browserTitle, LEGACY_ROUTE_ALIASES } from "./navigation/productNavigation";
import AppErrorBoundary from "./components/AppErrorBoundary";
import { useTelemetryBridge } from "./telemetry/useTelemetry";

function RequireAuth({ children }: { children: ReactNode }) {
  const { user, ready } = useAuth();
  const location = useLocation();
  if (!ready) return null;
  if (!user) return <Navigate to="/login" state={{ from: location }} replace />;
  return <>{children}</>;
}

function RequireRole({ min, children }: { min: RbacRole; children: ReactNode }) {
  const { user, ready, hasRole } = useAuth();
  const location = useLocation();
  if (!ready) return null;
  if (!user) return <Navigate to="/login" state={{ from: location }} replace />;
  if (!hasRole(min)) return <AccessDenied required={min} />;
  return <>{children}</>;
}

function AccessDenied({ required }: { required: RbacRole }) {
  return (
    <div className="flex flex-col items-center justify-center py-24 text-center">
      <ShieldAlert size={48} className="text-red-400 mb-4" />
      <h2 className="text-xl font-semibold text-white">403 — Access Denied</h2>
      <p className="text-sm text-gray-400 mt-2 max-w-md">
        Your role does not have permission to view this page. It requires the{" "}
        <span className="font-medium text-gray-200 capitalize">{required}</span>{" "}
        role or higher.
      </p>
      <Link to="/app/operations/process" className="mt-6 px-4 py-2 rounded bg-industrial-600 text-white text-sm hover:bg-industrial-500">
        Go to Process
      </Link>
    </div>
  );
}

const TagsPage = lazy(() => import("./pages/TagsPage"));
const TagDetailPage = lazy(() => import("./pages/TagDetailPage"));
const AdaptersPage = lazy(() => import("./pages/AdaptersPage"));
const DataRoutesPage = lazy(() => import("./pages/DataRoutesPage"));
const LivePage = lazy(() => import("./pages/LivePage"));
const SettingsPage = lazy(() => import("./pages/SettingsPage"));
const ExecutiveDashboard = lazy(() => import("./pages/ExecutiveDashboard"));
const ScadaDesigner = lazy(() => import("./pages/ScadaDesigner"));
const ScadaAlarmConsole = lazy(() => import("./pages/ScadaAlarmConsole"));
const KioskRuntime = lazy(() => import("./pages/KioskRuntime"));
const AiOperations = lazy(() => import("./pages/AiOperations"));
const OperationsInvestigationPage = lazy(() => import("./pages/OperationsInvestigationPage"));
const MaintenanceHub = lazy(() => import("./pages/MaintenanceHub"));
const OrgChartPage = lazy(() => import("./pages/OrgChartPage"));
const OeeDashboardPage = lazy(() => import("./pages/OeeDashboardPage"));
const ReliabilityPage = lazy(() => import("./pages/ReliabilityPage"));
const ReportsPage = lazy(() => import("./pages/ReportsPage"));
const DiagnosticsPage = lazy(() => import("./pages/DiagnosticsPage"));
const ConfigurationDeploymentPage = lazy(() => import("./pages/ConfigurationDeploymentPage"));
const RecoveryPage = lazy(() => import("./pages/RecoveryPage"));
const RecoveryAuditPage = lazy(() => import("./pages/RecoveryAuditPage"));
const SupportBundlePage = lazy(() => import("./pages/SupportBundlePage"));
const WorkspacesPage = lazy(() => import("./pages/WorkspacesPage"));
const VisualizationPage = lazy(() => import("./pages/VisualizationPage"));
const AssetModelPage = lazy(() => import("./pages/AssetModelPage"));
const MigrationStudioPage = lazy(() => import("./pages/MigrationStudioPage"));
const CommissioningPage = lazy(() => import("./pages/CommissioningPage"));
const CutoverPage = lazy(() => import("./pages/CutoverPage"));
const FieldReadinessPage = lazy(() => import("./pages/FieldReadinessPage"));

function view(element: ReactNode): ReactNode {
  return <AppErrorBoundary scope="page"><Suspense fallback={<PageFallback />}>{element}</Suspense></AppErrorBoundary>;
}

function roleView(min: RbacRole, element: ReactNode): ReactNode {
  return <RequireRole min={min}>{view(element)}</RequireRole>;
}

export default function App() {
  const { user } = useAuth();
  const location = useLocation();
  useEffect(() => { document.title = browserTitle(location.pathname); }, [location.pathname]);
  useTelemetryBridge(Boolean(user));
  return (
    <Routes>
      <Route path="/login" element={<LoginPage />} />
      <Route path="/app" element={<RequireAuth><AppLayout /></RequireAuth>}>
        <Route index element={view(<WorkspacesPage />)} />
        <Route path="operations/overview" element={<Navigate to="/app" replace />} />
        <Route path="operations/process" element={view(<KioskRuntime layoutType={LAYOUT_TYPES.ScadaProcess} />)} />
        <Route path="operations/trends" element={view(<LivePage />)} />
        <Route path="operations/alarms" element={view(<ScadaAlarmConsole />)} />
        <Route path="tags/:id" element={view(<TagDetailPage />)} />
        <Route path="maintenance/work-orders" element={roleView("operator", <MaintenanceHub />)} />
        <Route path="engineering/tags" element={roleView("supervisor", <TagsPage />)} />
        <Route path="engineering/connectivity" element={roleView("supervisor", <AdaptersPage />)} />
        <Route path="engineering/data-routes" element={roleView("supervisor", <DataRoutesPage />)} />
        <Route path="engineering/assets" element={roleView("supervisor", <AssetModelPage />)} />
        <Route path="engineering/migrations" element={roleView("supervisor", <MigrationStudioPage />)} />
        <Route path="engineering/commissioning" element={roleView("supervisor", <CommissioningPage />)} />
        <Route path="engineering/cutover" element={roleView("supervisor", <CutoverPage />)} />
        <Route path="engineering/visualization" element={roleView("admin", <VisualizationPage />)} />
        <Route path="engineering/visualization/process-screens" element={roleView("admin", <ScadaDesigner fixedType={LAYOUT_TYPES.ScadaProcess} />)} />
        <Route path="engineering/visualization/dashboards" element={roleView("admin", <ScadaDesigner fixedType={LAYOUT_TYPES.ExecutiveDashboard} />)} />
        <Route path="analytics/oee" element={view(<OeeDashboardPage />)} />
        <Route path="analytics/reliability" element={view(<ReliabilityPage />)} />
        <Route path="analytics/reports" element={roleView("supervisor", <ReportsPage />)} />
        <Route path="analytics/operations-advisor" element={roleView("supervisor", <OperationsInvestigationPage />)} />
        <Route path="analytics/advisory" element={roleView("supervisor", <AiOperations />)} />
        <Route path="system/gateway" element={roleView("supervisor", <SettingsPage />)} />
        <Route path="system/diagnostics" element={roleView("supervisor", <DiagnosticsPage />)} />
        <Route path="system/field-readiness" element={roleView("admin", <FieldReadinessPage />)} />
        <Route path="system/config-deployment" element={roleView("admin", <ConfigurationDeploymentPage />)} />
        <Route path="system/recovery" element={roleView("admin", <RecoveryPage />)} />
        <Route path="system/recovery-audit" element={roleView("admin", <RecoveryAuditPage />)} />
        <Route path="system/support-bundle" element={roleView("admin", <SupportBundlePage />)} />
        <Route path="system/users/org-chart" element={roleView("admin", <OrgChartPage />)} />
        {LEGACY_ROUTE_ALIASES.map(([path, target]) => <Route key={path} path={path} element={<Navigate to={target} replace />} />)}
        <Route path="org-chart" element={<Navigate to="/app/system/users/org-chart" replace />} />
      </Route>
      <Route path="/dashboard" element={<RequireAuth><ExecutiveLayout /></RequireAuth>}>
        <Route index element={view(<ExecutiveDashboard />)} />
        <Route path="alarms" element={<Navigate to="/app/operations/alarms" replace />} />
      </Route>
      <Route path="*" element={<Navigate to="/app" replace />} />
    </Routes>
  );
}
