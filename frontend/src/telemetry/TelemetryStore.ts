// =====================================================
// EdgeGateway — Global telemetry & alarm store
//
// TASARIM NOTU: Canlı değerler React state'inde TUTULMAZ.
// SignalR saniyede 4 toplu mesaj gönderir; bunları bir context state'ine
// yazmak tüm SCADA tuvalini (onlarca widget) her tikte yeniden render eder.
//
// Bunun yerine değerler sınıf içinde saklanır ve widget'lar YALNIZCA
// ilgilendikleri etikete abone olur. Bir etiket güncellendiğinde sadece
// o etikete bağlı widget'lar yeniden render olur.
// =====================================================

import type { TagValue } from "@/api/types";
import type { ScadaAlarmEvent } from "@/api/scada";
import type { WorkOrderChangeEvent } from "@/api/workorders";

type TagListener = (value: TagValue) => void;
type AlarmListener = (event: ScadaAlarmEvent) => void;
type WorkOrderListener = (event: WorkOrderChangeEvent) => void;
type StatusListener = (connected: boolean) => void;

export class TelemetryStore {
  /** TagId → son bilinen değer. */
  private readonly values = new Map<string, TagValue>();

  /** TagId → o etiketi izleyen geri çağrılar. */
  private readonly tagListeners = new Map<string, Set<TagListener>>();

  /** Tüm etiketleri izleyen dinleyiciler (canlı akış sayfası). */
  private readonly globalListeners = new Set<TagListener>();

  private readonly alarmListeners = new Set<AlarmListener>();
  private readonly workOrderListeners = new Set<WorkOrderListener>();
  private readonly statusListeners = new Set<StatusListener>();

  private connected = false;

  // --------------------------------------------------- okuma

  /** Bir etiketin son değeri (yoksa undefined). */
  getValue(tagId: string): TagValue | undefined {
    return this.values.get(tagId);
  }

  /** Tüm bilinen etiket kimlikleri. */
  getKnownTagIds(): string[] {
    return [...this.values.keys()];
  }

  isConnected(): boolean {
    return this.connected;
  }

  // --------------------------------------------------- yazma (SignalR)

  /** SignalR'dan gelen toplu güncellemeyi uygular. */
  applyBatch(batch: TagValue[]): void {
    for (const tv of batch) {
      if (!tv?.tagId) continue;
      const previous = this.values.get(tv.tagId);
      // REST snapshots can complete after SignalR. Source/gateway timestamps make
      // the merge monotonic so an old snapshot never overwrites a newer delta.
      if (previous && Date.parse(previous.timestamp) > Date.parse(tv.timestamp)) continue;
      this.values.set(tv.tagId, tv);

      const listeners = this.tagListeners.get(tv.tagId);
      if (listeners) {
        for (const cb of listeners) {
          try {
            cb(tv);
          } catch (err) {
            console.error("Telemetry listener failed:", err);
          }
        }
      }

      for (const cb of this.globalListeners) {
        try {
          cb(tv);
        } catch (err) {
          console.error("Global telemetry listener failed:", err);
        }
      }
    }
  }

  /** Anlık görüntülerle (REST) tohumlar — SignalR bağlanmadan önce değer göstermek için. */
  seed(values: TagValue[]): void {
    this.applyBatch(values);
  }

  emitAlarm(event: ScadaAlarmEvent): void {
    for (const cb of this.alarmListeners) {
      try {
        cb(event);
      } catch (err) {
        console.error("Alarm listener failed:", err);
      }
    }
  }

  emitWorkOrder(event: WorkOrderChangeEvent): void {
    for (const cb of this.workOrderListeners) {
      try {
        cb(event);
      } catch (err) {
        console.error("Work order listener failed:", err);
      }
    }
  }

  setConnected(value: boolean): void {
    if (this.connected === value) return;
    this.connected = value;
    for (const cb of this.statusListeners) {
      try {
        cb(value);
      } catch (err) {
        console.error("Status listener failed:", err);
      }
    }
  }

  // --------------------------------------------------- abonelik

  /** Tek bir etikete abone olur. Dönen fonksiyon aboneliği kaldırır. */
  subscribeTag(tagId: string, cb: TagListener): () => void {
    let set = this.tagListeners.get(tagId);
    if (!set) {
      set = new Set();
      this.tagListeners.set(tagId, set);
    }
    set.add(cb);

    return () => {
      const current = this.tagListeners.get(tagId);
      if (!current) return;
      current.delete(cb);
      if (current.size === 0) this.tagListeners.delete(tagId);
    };
  }

  /** Her etiket güncellemesine abone olur (yalnızca gerçekten gerekliyse kullanın). */
  subscribeAll(cb: TagListener): () => void {
    this.globalListeners.add(cb);
    return () => this.globalListeners.delete(cb);
  }

  subscribeAlarms(cb: AlarmListener): () => void {
    this.alarmListeners.add(cb);
    return () => this.alarmListeners.delete(cb);
  }

  subscribeWorkOrders(cb: WorkOrderListener): () => void {
    this.workOrderListeners.add(cb);
    return () => this.workOrderListeners.delete(cb);
  }

  subscribeStatus(cb: StatusListener): () => void {
    this.statusListeners.add(cb);
    return () => this.statusListeners.delete(cb);
  }

  listenerCount(tagId?: string): number {
    if (tagId) return this.tagListeners.get(tagId)?.size ?? 0;
    return [...this.tagListeners.values()].reduce((n, set) => n + set.size, 0);
  }

  clear(): void { this.values.clear(); }
}

/** Uygulama genelinde tek örnek. */
export const telemetryStore = new TelemetryStore();
