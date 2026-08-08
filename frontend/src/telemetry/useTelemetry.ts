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
export function useTelemetryBridge(): void {
  const connRef = useRef<HubConnection | null>(null);

  useEffect(() => {
    let disposed = false;

    // REST anlık görüntüsüyle tohumla — ilk boyamada değerler görünsün.
    getTagSnapshots()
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
      .configureLogging(LogLevel.Error)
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

    conn
      .start()
      .then(() => !disposed && telemetryStore.setConnected(true))
      .catch((err) => {
        console.warn("SignalR bağlantısı kurulamadı:", err?.message ?? err);
        telemetryStore.setConnected(false);
      });

    return () => {
      disposed = true;
      telemetryStore.setConnected(false);
      if (conn.state !== HubConnectionState.Disconnected) {
        conn.stop().catch(() => undefined);
      }
      connRef.current = null;
    };
  }, []);
}
