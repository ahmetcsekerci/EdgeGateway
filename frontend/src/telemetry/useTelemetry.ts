// =====================================================
// EdgeGateway — Telemetry hooks + SignalR bridge
// =====================================================

import { useEffect, useRef, useState, useSyncExternalStore } from "react";
import {
  HubConnectionBuilder,
  HubConnection,
  HubConnectionState,
  LogLevel,
} from "@microsoft/signalr";
import type { TagValue } from "@/api/types";
import type { ScadaAlarmEvent } from "@/api/scada";
import type { WorkOrderChangeEvent } from "@/api/workorders";
import { telemetryStore } from "./TelemetryStore";
import { getTagSnapshots } from "@/api/client";

/**
 * Tek bir etiketin canlı değerine abone olur.
 * YALNIZCA bu etiket güncellendiğinde bileşen yeniden render olur.
 */
export function useTagValue(tagId: string | undefined): TagValue | undefined {
  const [value, setValue] = useState<TagValue | undefined>(() =>
    tagId ? telemetryStore.getValue(tagId) : undefined,
  );

  useEffect(() => {
    if (!tagId) {
      setValue(undefined);
      return;
    }

    // Abone olurken mevcut değeri hemen al (widget boş görünmesin).
    setValue(telemetryStore.getValue(tagId));

    return telemetryStore.subscribeTag(tagId, setValue);
  }, [tagId]);

  return value;
}

/** Etiketin sayısal değeri; yoksa varsayılan. */
export function useTagNumber(tagId: string | undefined, fallback = 0): number {
  const tv = useTagValue(tagId);
  return tv?.value ?? fallback;
}

/** SignalR bağlantı durumu. */
export function useTelemetryConnected(): boolean {
  return useSyncExternalStore(
    (cb) => telemetryStore.subscribeStatus(cb),
    () => telemetryStore.isConnected(),
    () => false,
  );
}

/** Gelen alarm olaylarına abone olur. */
export function useAlarmStream(onAlarm: (e: ScadaAlarmEvent) => void): void {
  const ref = useRef(onAlarm);
  ref.current = onAlarm;

  useEffect(
    () => telemetryStore.subscribeAlarms((e) => ref.current(e)),
    [],
  );
}

/** Gerçek zamanlı iş emri (Kanban) değişikliklerine abone olur. */
export function useWorkOrderStream(
  onChange: (e: WorkOrderChangeEvent) => void,
): void {
  const ref = useRef(onChange);
  ref.current = onChange;

  useEffect(
    () => telemetryStore.subscribeWorkOrders((e) => ref.current(e)),
    [],
  );
}

/**
 * Uygulama başına BİR kez kurulan SignalR köprüsü.
 * Gelen mesajları global store'a yazar; React state'i güncellemez.
 */
export function useTelemetryBridge(enabled = true): void {
  const connRef = useRef<HubConnection | null>(null);

  useEffect(() => {
    if (!enabled) {
      telemetryStore.setConnected(false);
      return;
    }
    let disposed = false;
    const controller = new AbortController();

    // REST anlık görüntüsüyle tohumla — ilk boyamada değerler görünsün.
    getTagSnapshots(controller.signal)
      .then((snapshots) => {
        if (disposed) return;
        telemetryStore.seed(
          snapshots
            .filter((s) => s.value != null)
            .map<TagValue>((s) => ({
              tagId: s.tagId,
              value: s.value ?? 0,
              quality: s.quality,
              timestamp: s.timestamp ?? new Date().toISOString(),
              sourceTimestamp: s.timestamp ?? new Date().toISOString(),
            })),
        );
      })
      .catch(() => {
        /* tohumlama kritik değil */
      });

    const hubUrl =
      typeof window !== "undefined" && window.location?.origin
        ? `${window.location.origin}/hubs/edge`
        : "/hubs/edge";

    const conn = new HubConnectionBuilder()
      // JWT'yi SignalR bağlantısına ekle (negotiate + WebSocket).
      .withUrl(hubUrl, {
        accessTokenFactory: () =>
          localStorage.getItem("edgegateway_token") ?? "",
      })
      // Connection state is surfaced in the shell. The SignalR client's own
      // negotiation logging cannot distinguish an intentional disposal race.
      .configureLogging(LogLevel.None)
      .withAutomaticReconnect([0, 1000, 2000, 5000, 10000])
      .build();

    conn.on("TagValueBatch", (batch: TagValue[]) => {
      if (Array.isArray(batch)) telemetryStore.applyBatch(batch);
    });

    conn.on("TagValueUpdate", (tv: TagValue) => {
      if (tv?.tagId) telemetryStore.applyBatch([tv]);
    });

    conn.on("AlarmEvent", (evt: ScadaAlarmEvent) => {
      if (evt?.id != null) telemetryStore.emitAlarm(evt);
    });

    conn.on("WorkOrderChanged", (evt: WorkOrderChangeEvent) => {
      if (evt?.id) telemetryStore.emitWorkOrder(evt);
    });

    conn.onreconnected(() => telemetryStore.setConnected(true));
    conn.onreconnecting(() => telemetryStore.setConnected(false));
    conn.onclose(() => telemetryStore.setConnected(false));

    connRef.current = conn;

    // Defer start one task so React StrictMode's diagnostic mount/unmount does
    // not begin a negotiation that it immediately disposes.
    let retryTimer: number | undefined;
    let retryIndex = 0;
    const retryDelays = [0, 1_000, 2_000, 5_000, 10_000];
    const startConnection = () => {
      if (disposed) return;
      conn.start()
        .then(() => {
          retryIndex = 0;
          if (!disposed) telemetryStore.setConnected(true);
        })
        .catch((err) => {
          if (disposed) return;
          telemetryStore.setConnected(false);
          const delay = retryDelays[Math.min(retryIndex++, retryDelays.length - 1)];
          retryTimer = window.setTimeout(startConnection, delay);
          // The disconnected status is the actionable normal-outage signal. Keep
          // expected negotiation failures out of error channels while retrying.
          if (retryIndex === 1) console.info("Live data unavailable; retrying connection.", err?.message ?? err);
        });
    };
    const startTimer = window.setTimeout(startConnection, 0);

    return () => {
      disposed = true;
      window.clearTimeout(startTimer);
      if (retryTimer !== undefined) window.clearTimeout(retryTimer);
      controller.abort();
      telemetryStore.setConnected(false);
      if (conn.state !== HubConnectionState.Disconnected) {
        conn.stop().catch(() => undefined);
      }
      connRef.current = null;
    };
  }, [enabled]);
}
