import { Routes, Route, Navigate } from "react-router-dom";
import AppLayout from "./layouts/AppLayout";
import Dashboard from "./pages/Dashboard";
import TagsPage from "./pages/TagsPage";
import AdaptersPage from "./pages/AdaptersPage";
import LivePage from "./pages/LivePage";
import SettingsPage from "./pages/SettingsPage";
import ExecutiveLayout from "./layouts/ExecutiveLayout";
import ExecutiveDashboard from "./pages/ExecutiveDashboard";
import AlarmCenter from "./pages/AlarmCenter";
import ScadaDesigner from "./pages/ScadaDesigner";
import ScadaAlarmConsole from "./pages/ScadaAlarmConsole";
import KioskRuntime from "./pages/KioskRuntime";
import AiOperations from "./pages/AiOperations";
import { LAYOUT_TYPES } from "./api/scada";

export default function App() {
  return (
    <Routes>
      {/* Technical User — Gateway Setup & Operations */}
      <Route path="/app" element={<AppLayout />}>
        <Route index element={<Dashboard />} />
        <Route path="tags" element={<TagsPage />} />
        <Route path="adapters" element={<AdaptersPage />} />
        <Route path="live" element={<LivePage />} />
        {/* Tasarımcı ve çalışma zamanı TAMAMEN ayrı rotalar. */}
        <Route
          path="scada"
          element={<Navigate to="/app/scada/designer" replace />}
        />
        <Route
          path="scada/designer"
          element={<ScadaDesigner fixedType={LAYOUT_TYPES.ScadaProcess} />}
        />
        <Route
          path="scada/runtime"
          element={<KioskRuntime layoutType={LAYOUT_TYPES.ScadaProcess} />}
        />
        <Route
          path="dashboard/designer"
          element={
            <ScadaDesigner fixedType={LAYOUT_TYPES.ExecutiveDashboard} />
          }
        />
        <Route
          path="dashboard/runtime"
          element={
            <KioskRuntime layoutType={LAYOUT_TYPES.ExecutiveDashboard} />
          }
        />
        <Route path="alarms" element={<ScadaAlarmConsole />} />
        <Route path="ai" element={<AiOperations />} />
        <Route path="settings" element={<SettingsPage />} />
      </Route>

      {/* Executive / CEO — High-Level KPIs & Alarms */}
      <Route path="/dashboard" element={<ExecutiveLayout />}>
        <Route index element={<ExecutiveDashboard />} />
        <Route path="alarms" element={<AlarmCenter />} />
      </Route>

      <Route path="*" element={<Navigate to="/app" replace />} />
    </Routes>
  );
}
