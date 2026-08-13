import { useEffect, useState } from "react";
import type { TagValue } from "@/api/types";
import { telemetryStore } from "@/telemetry/TelemetryStore";
import { useTelemetryConnected } from "@/telemetry/useTelemetry";

export interface SignalRState {
  connected: boolean;
  reconnecting: boolean;
  error: string | null;
  lastReceived: TagValue | null;
}

/**
 * Compatibility view over the application-owned telemetry connection.
 * Components subscribe to the shared store; they never negotiate or dispose a hub themselves.
 */
export function useEdgeSignalR(onTagValue?: (tv: TagValue) => void): SignalRState {
  const connected = useTelemetryConnected();
  const [lastReceived, setLastReceived] = useState<TagValue | null>(null);

  useEffect(() => telemetryStore.subscribeAll((value) => {
    setLastReceived(value);
    onTagValue?.(value);
  }), [onTagValue]);

  return {
    connected,
    reconnecting: !connected,
    error: connected ? null : "Live data unavailable — polling fallback active",
    lastReceived,
  };
}
