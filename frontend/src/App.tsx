import { lazy, Suspense, type ReactNode } from "react";
import { Routes, Route, Navigate, useLocation } from "react-router-dom";
import AppLayout from "./layouts/AppLayout";
import ExecutiveLayout from "./layouts/ExecutiveLayout";
import PageFallback from "./components/PageFallback";
import LoginPage from "./pages/LoginPage";
import { useAuth } from "./auth/AuthContext";
import { LAYOUT_TYPES } from "./api/scada";

/** Kimlik doğrulaması yoksa /login'e yönlendiren rota koruması. */
function RequireAuth({ children }: { children: ReactNode }) {
  const { user, ready } = useAuth();
  const location = useLocation();
  if (!ready) return null; // ilk token çözümü bitene kadar bekle
  if (!user) return <Navigate to="/login" state={{ from: location }} replace />;
  return <>{children}</>;
}

// --- Kod bölme (code splitting) -------------------------------------------
// Sayfa bileşenleri React.lazy ile ayrı parçalara (chunk) bölünür; ana paket
// (index) yalnızca uygulama kabuğunu + yönlendiriciyi içerir. Ağır bağımlılıklar
// yalnızca ilgili rota ziyaret edildiğinde indirilir:
//   • ScadaDesigner / KioskRuntime → tasarımcı tuvali + SCADA widget'ları (recharts)
//   • TagsPage                     → içe/dışa aktarım modalı (xlsx dinamik yüklenir)
//   • ExecutiveDashboard / AlarmCenter → yönetici KPI grafikleri
const Dashboard = lazy(() => import("./pages/Dashboard"));
const TagsPage = lazy(() => import("./pages/TagsPage"));
const TagDetailPage = lazy(() => import("./pages/TagDetailPage"));
const AdaptersPage = lazy(() => import("./pages/AdaptersPage"));
const LivePage = lazy(() => import("./pages/LivePage"));
const SettingsPage = lazy(() => import("./pages/SettingsPage"));
const ExecutiveDashboard = lazy(() => import("./pages/ExecutiveDashboard"));
const AlarmCenter = lazy(() => import("./pages/AlarmCenter"));
const ScadaDesigner = lazy(() => import("./pages/ScadaDesigner"));
const ScadaAlarmConsole = lazy(() => import("./pages/ScadaAlarmConsole"));
const KioskRuntime = lazy(() => import("./pages/KioskRuntime"));
const AiOperations = lazy(() => import("./pages/AiOperations"));

/**
 * Lazy bir sayfa bileşenini Suspense sınırına sarar. Kabuk (kenar çubuğu)
 * görünür kalırken yalnızca içerik alanı yükleme iskeletiyle değişir.
 */
function view(element: ReactNode): ReactNode {
  return <Suspense fallback={<PageFallback />}>{element}</Suspense>;
}

export default function App() {
  return (
    <Routes>
      {/* Public authentication route */}
      <Route path="/login" element={<LoginPage />} />

      {/* Technical User — Gateway Setup & Operations (auth required) */}
      <Route
        path="/app"
        element={
          <RequireAuth>
            <AppLayout />
          </RequireAuth>
        }
      >
        <Route index element={view(<Dashboard />)} />
        <Route path="tags" element={view(<TagsPage />)} />
        {/* Tekil etiket detay görünümü: canlı+geçmiş trend, ayarlar, bağlı alarmlar */}
        <Route path="tags/:id" element={view(<TagDetailPage />)} />
        <Route path="adapters" element={view(<AdaptersPage />)} />
        <Route path="live" element={view(<LivePage />)} />
        {/* Tasarımcı ve çalışma zamanı TAMAMEN ayrı rotalar. */}
        <Route
          path="scada"
          element={<Navigate to="/app/scada/designer" replace />}
        />
        <Route
          path="scada/designer"
          element={view(<ScadaDesigner fixedType={LAYOUT_TYPES.ScadaProcess} />)}
        />
        <Route
          path="scada/runtime"
          element={view(<KioskRuntime layoutType={LAYOUT_TYPES.ScadaProcess} />)}
        />
        <Route
          path="dashboard/designer"
          element={view(
            <ScadaDesigner fixedType={LAYOUT_TYPES.ExecutiveDashboard} />,
          )}
        />
        <Route
          path="dashboard/runtime"
          element={view(
            <KioskRuntime layoutType={LAYOUT_TYPES.ExecutiveDashboard} />,
          )}
        />
        <Route path="alarms" element={view(<ScadaAlarmConsole />)} />
        <Route path="ai" element={view(<AiOperations />)} />
        <Route path="settings" element={view(<SettingsPage />)} />
      </Route>

      {/* Executive / CEO — High-Level KPIs & Alarms (auth required) */}
      <Route
        path="/dashboard"
        element={
          <RequireAuth>
            <ExecutiveLayout />
          </RequireAuth>
        }
      >
        <Route index element={view(<ExecutiveDashboard />)} />
        <Route path="alarms" element={view(<AlarmCenter />)} />
      </Route>

      <Route path="*" element={<Navigate to="/app" replace />} />
    </Routes>
  );
}
