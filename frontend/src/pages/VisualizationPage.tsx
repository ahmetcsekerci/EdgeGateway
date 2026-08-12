import { Link } from "react-router-dom";
import { LayoutDashboard, Presentation } from "lucide-react";

/** Entry point for existing visualization designers; C6 owns designer internals. */
export default function VisualizationPage() {
  return (
    <div className="space-y-6 max-w-4xl">
      <div>
        <h1 className="text-2xl font-semibold text-white">Visualization</h1>
        <p className="mt-1 text-sm text-gray-400">Engineer process screens and management dashboards.</p>
      </div>
      <div className="grid gap-4 md:grid-cols-2">
        <Destination to="/app/engineering/visualization/process-screens" icon={LayoutDashboard} title="Process Screens" detail="Design the screens operators open from Operations → Process." />
        <Destination to="/app/engineering/visualization/dashboards" icon={Presentation} title="Management Dashboards" detail="Design KPI dashboards opened from Analytics." />
      </div>
    </div>
  );
}

function Destination({ to, icon: Icon, title, detail }: { to: string; icon: typeof LayoutDashboard; title: string; detail: string }) {
  return <Link to={to} className="rounded-lg border border-gray-800 bg-gray-950/60 p-5 hover:border-industrial-600 focus-visible:outline-none focus-visible:ring-2 focus-visible:ring-industrial-500">
    <Icon className="text-industrial-400" size={22} />
    <h2 className="mt-4 font-semibold text-white">{title}</h2>
    <p className="mt-1 text-sm text-gray-400">{detail}</p>
  </Link>;
}
