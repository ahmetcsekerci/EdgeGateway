import { Component, type ErrorInfo, type ReactNode } from "react";

interface Props { children: ReactNode; scope?: "application" | "page" }
interface State { error: Error | null }

/** Last-resort render boundary. It keeps a useful, retryable document instead of a blank root. */
export default class AppErrorBoundary extends Component<Props, State> {
  state: State = { error: null };

  static getDerivedStateFromError(error: Error): State { return { error }; }

  componentDidCatch(error: Error, info: ErrorInfo) {
    console.error(`[${this.props.scope ?? "application"}-error-boundary]`, error, info.componentStack);
  }

  private retry = () => {
    // A failed dynamic import is cached as a rejected promise by the module
    // loader, so a document retry is required for both boundary scopes.
    window.location.reload();
  };

  render() {
    if (!this.state.error) return this.props.children;
    const application = this.props.scope === "application";
    return (
      <main className="flex min-h-[50vh] items-center justify-center bg-background p-6" role="main">
        <section role="alert" className="max-w-lg rounded-lg border border-red-800/60 bg-card p-6 text-center shadow-lg">
          <h1 className="text-lg font-semibold text-gray-100">{application ? "Application could not render" : "Page could not render"}</h1>
          <p className="mt-2 text-sm text-gray-400">The current view encountered an unexpected error. Your session and saved data are unchanged.</p>
          <button type="button" onClick={this.retry} className="mt-5 rounded bg-industrial-600 px-4 py-2 text-sm font-medium text-white hover:bg-industrial-500">
            {application ? "Reload application" : "Retry page"}
          </button>
        </section>
      </main>
    );
  }
}
