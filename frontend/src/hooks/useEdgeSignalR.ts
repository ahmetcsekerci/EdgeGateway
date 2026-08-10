// =====================================================
// EdgeGateway — SignalR Real-Time Hook
// Connects to /hubs/edge for live TagValue streaming
// =====================================================

import { useEffect, useRef, useCallback, useState } from "react";
import {
  HubConnectionBuilder,
  HubConnection,
  HubConnectionState,
  LogLevel,
} from "@microsoft/signalr";
import type { TagValue } from "@/api/types";

export interface SignalRState {
  connected: boolean;
  reconnecting: boolean;
  error: string | null;
  lastReceived: TagValue | null;
}

export function useEdgeSignalR(onTagValue?: (tv: TagValue) => void) {
  const connectionRef = useRef<HubConnection | null>(null);
  const [state, setState] = useState<SignalRState>({
    connected: false,
    reconnecting: false,
    error: null,
    lastReceived: null,
  });

  const start = useCallback(async () => {
    // Fallback-safe hub URL — never undefined
    const hubUrl =
      typeof window !== "undefined" && window.location?.origin
        ? `${window.location.origin}/hubs/edge`
        : "/hubs/edge";

    try {
      const conn = new HubConnectionBuilder()
        .withUrl(hubUrl, {
          accessTokenFactory: () =>
            localStorage.getItem("edgegateway_token") ?? "",
        })
        .configureLogging(LogLevel.Warning)
        .withAutomaticReconnect([0, 1000, 2000, 5000, 10000])
        .build();

      // Ağ geçidi telemetriyi 250ms'lik pencerelerde birleştirip toplu gönderir
      // (TelemetryBroadcaster). Tek değerli "TagValueUpdate" geriye dönük
      // uyumluluk için korunur.
      conn.on("TagValueBatch", (batch: TagValue[]) => {
        if (!Array.isArray(batch) || batch.length === 0) return;
        setState((prev) => ({
          ...prev,
          error: null,
          lastReceived: batch[batch.length - 1],
        }));
        for (const tv of batch) {
          onTagValue?.(tv);
        }
      });

      conn.on("TagValueUpdate", (tv: TagValue) => {
        setState((prev) => ({ ...prev, error: null, lastReceived: tv }));
        onTagValue?.(tv);
      });

      conn.onreconnecting(() => {
        setState((prev) => ({ ...prev, connected: false, reconnecting: true }));
      });

      conn.onreconnected(() => {
        setState((prev) => ({
          ...prev,
          connected: true,
          reconnecting: false,
          error: null,
        }));
      });

      conn.onclose(() => {
        setState((prev) => ({
          ...prev,
          connected: false,
          reconnecting: false,
        }));
      });

      connectionRef.current = conn;

      await conn.start();
      setState((prev) => ({
        ...prev,
        connected: true,
        reconnecting: false,
        error: null,
      }));
    } catch (err) {
      // Graceful fallback — SignalR unavailable, app still renders
      console.warn(
        "SignalR negotiation failed (non-fatal):",
        err instanceof Error ? err.message : String(err),
      );
      setState((prev) => ({
        ...prev,
        connected: false,
        reconnecting: false,
        error: "Live data unavailable — polling fallback active",
      }));
    }
  }, [onTagValue]);

  const stop = useCallback(async () => {
    const conn = connectionRef.current;
    if (conn && conn.state !== HubConnectionState.Disconnected) {
      await conn.stop();
    }
    connectionRef.current = null;
    setState((prev) => ({
      ...prev,
      connected: false,
      reconnecting: false,
    }));
  }, []);

  useEffect(() => {
    start();
    return () => {
      stop();
    };
  }, [start, stop]);

  return state;
}
