// =====================================================
// EdgeGateway — Per-Widget Error Boundary
// Isolates individual widget crashes so one failing
// widget does not bring down the entire SCADA screen.
// =====================================================

import { Component, type ErrorInfo, type ReactNode } from "react";
import { AlertTriangle } from "lucide-react";

interface Props {
  widgetTitle?: string;
  widgetType?: string;
  children: ReactNode;
  /** Called when a widget error is caught (telemetry/logging hook) */
  onError?: (error: Error, info: ErrorInfo) => void;
}

interface State {
  hasError: boolean;
  error: Error | null;
}

export class WidgetErrorBoundary extends Component<Props, State> {
  constructor(props: Props) {
    super(props);
    this.state = { hasError: false, error: null };
  }

  static getDerivedStateFromError(error: Error): State {
    return { hasError: true, error };
  }

  componentDidCatch(error: Error, info: ErrorInfo): void {
    console.error(
      `[WidgetErrorBoundary] ${this.props.widgetType ?? "widget"}`,
      error,
      info.componentStack,
    );
    this.props.onError?.(error, info);
  }

  handleRetry = () => {
    this.setState({ hasError: false, error: null });
  };

  render() {
    if (this.state.hasError) {
      return (
        <div className="w-full h-full flex flex-col items-center justify-center gap-1.5 bg-red-950/30 border border-red-900/50 rounded-lg px-2 py-3 text-center">
          <AlertTriangle size={18} className="text-red-400" />
          <span className="text-[10px] text-red-300 font-medium leading-snug">
            {this.props.widgetTitle ?? this.props.widgetType ?? "Widget"} hatası
          </span>
          <span className="text-[9px] text-red-500 max-w-40 leading-snug">
            {this.state.error?.message ?? "Beklenmeyen hata"}
          </span>
          <button
            onClick={this.handleRetry}
            className="text-[10px] text-cyan-400 hover:text-cyan-300 underline mt-0.5 focus:outline-none"
          >
            Tekrar dene
          </button>
        </div>
      );
    }

    return this.props.children;
  }
}
