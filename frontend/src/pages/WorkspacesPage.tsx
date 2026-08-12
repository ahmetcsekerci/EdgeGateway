import { Link } from "react-router-dom";
import { useAuth, type RbacRole } from "../auth/AuthContext";

const workspaces: Array<{ name: string; minimum: RbacRole; links: Array<[string, string]> }> = [
  { name: "Operator", minimum: "viewer", links: [["Process", "/app/scada/runtime"], ["Alarms", "/app/alarms"], ["Trends", "/app/live"], ["Shift status", "/app/oee"]] },
  { name: "Maintenance", minimum: "operator", links: [["Incidents & work orders", "/app/maintenance"], ["Equipment", "/app/tags"], ["Diagnostics", "/app/settings/diagnostics"]] },
  { name: "Engineering", minimum: "supervisor", links: [["Devices & adapters", "/app/adapters"], ["Tags", "/app/tags"], ["SCADA designer", "/app/scada/designer"], ["Commissioning", "/app/adapters"]] },
  { name: "Management", minimum: "viewer", links: [["OEE & downtime", "/app/oee"], ["Reports", "/app/reports"], ["Executive KPIs", "/dashboard"]] },
];

/** Persona entry points reuse the same role hierarchy as route authorization. */
export default function WorkspacesPage() {
  const { hasRole } = useAuth();
  return <div className="p-6"><h1 className="text-2xl font-semibold text-white mb-2">Workspaces</h1>
    <p className="text-gray-400 mb-6">Choose the tools for your current operational role.</p>
    <div className="grid gap-5 lg:grid-cols-2">{workspaces.filter(w => hasRole(w.minimum)).map(w =>
      <section key={w.name} className="rounded-lg border border-gray-700 bg-gray-900 p-5">
        <h2 className="text-xl text-white mb-4">{w.name} Workspace</h2>
        <div className="grid grid-cols-2 gap-3">{w.links.map(([label, path]) =>
          <Link key={label} to={path} className="min-h-14 flex items-center rounded bg-gray-800 px-4 text-gray-100 focus:ring-2 focus:ring-blue-400 hover:bg-gray-700">{label}</Link>)}</div>
      </section>)}</div></div>;
}
