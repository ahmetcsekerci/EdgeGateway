// =====================================================
// EdgeGateway — Kalıcı aktif alarm bandı
//
// Onaylanmamış aktif alarmlar varken ekranın altında sabit durur,
// kritik alarmda yanıp söner ve isteğe bağlı sesli uyarı verir.
// =====================================================

import { useCallback, useEffect, useRef, useState } from "react";
import { Link } from "react-router-dom";
import { AlertTriangle, BellRing, BellOff, Check, ChevronRight } from "lucide-react";
import {
  acknowledgeAllAlarms, getActiveAlarms, isAlarmUnacked, severityRank,
  type ScadaAlarmEvent,
} from "@/api/scada";
import { useAlarmStream } from "@/telemetry/useTelemetry";

const AUDIO_PREF_KEY = "edgegateway_alarm_audio";

export default function AlarmBanner() {
  const [alarms, setAlarms] = useState<ScadaAlarmEvent[]>([]);
  const [audioOn, setAudioOn] = useState(
    () => localStorage.getItem(AUDIO_PREF_KEY) === "1",
  );
  const [acking, setAcking] = useState(false);
  const audioCtxRef = useRef<AudioContext | null>(null);
  const lastBeepRef = useRef(0);

  const refresh = useCallback(async () => {
    try {
      setAlarms(await getActiveAlarms());
    } catch {
      /* band kritik değil — sessizce geç */
    }
  }, []);

  useEffect(() => {
    refresh();
    const iv = setInterval(refresh, 10_000);
    return () => clearInterval(iv);
  }, [refresh]);

  // SignalR'dan gelen alarm olaylarında listeyi anında tazele.
  useAlarmStream(useCallback(() => { refresh(); }, [refresh]));

  const unacked = alarms.filter((a) => isAlarmUnacked(a.state));
  const worst = unacked.reduce<ScadaAlarmEvent | null>(
    (acc, a) => (!acc || severityRank(a.severity) > severityRank(acc.severity) ? a : acc),
    null,
  );
  const critical = unacked.some((a) => a.severity === "Critical");

  // Reserve the banner's compact row in SCADA viewports, including fixed
  // Runtime Focus. This keeps acknowledgements visible without covering the
  // bottom of the process canvas.
  useEffect(() => {
    document.documentElement.style.setProperty(
      "--edge-alarm-banner-height",
      unacked.length > 0 ? "44px" : "0px",
    );
    return () => document.documentElement.style.setProperty("--edge-alarm-banner-height", "0px");
  }, [unacked.length]);

  // --- sesli uyarı (Web Audio; harici dosya gerektirmez) ---
  useEffect(() => {
    if (!audioOn || unacked.length === 0) return;

    const beep = () => {
      const now = Date.now();
      if (now - lastBeepRef.current < 2500) return;
      lastBeepRef.current = now;

      try {
        audioCtxRef.current ??= new AudioContext();
        const ctx = audioCtxRef.current;
        if (ctx.state === "suspended") void ctx.resume();

        const osc = ctx.createOscillator();
        const gain = ctx.createGain();
        osc.type = "square";
        osc.frequency.value = critical ? 880 : 590;
        gain.gain.setValueAtTime(0.05, ctx.currentTime);
        gain.gain.exponentialRampToValueAtTime(0.0001, ctx.currentTime + 0.28);
        osc.connect(gain).connect(ctx.destination);
        osc.start();
        osc.stop(ctx.currentTime + 0.3);
      } catch {
        /* tarayıcı otomatik ses çalmayı engellemiş olabilir */
      }
    };

    beep();
    const iv = setInterval(beep, 3000);
    return () => clearInterval(iv);
  }, [audioOn, unacked.length, critical]);

  const toggleAudio = () => {
    setAudioOn((prev) => {
      const next = !prev;
      localStorage.setItem(AUDIO_PREF_KEY, next ? "1" : "0");
      // Kullanıcı hareketiyle AudioContext'i başlat (otomatik oynatma kısıtı).
      if (next) {
        try {
          audioCtxRef.current ??= new AudioContext();
          void audioCtxRef.current.resume();
        } catch {
          /* yok say */
        }
      }
      return next;
    });
  };

  const ackAll = async () => {
    setAcking(true);
    try {
      await acknowledgeAllAlarms("operator");
      await refresh();
    } catch (err) {
      console.error("Toplu onay başarısız:", err);
    } finally {
      setAcking(false);
    }
  };

  if (unacked.length === 0) return null;

  const bg = critical ? "bg-red-950/95 border-red-700" : "bg-amber-950/95 border-amber-700";
  const accent = critical ? "text-red-300" : "text-amber-300";

  return (
    <>
      {/* Kritik alarmda yanıp sönme — CSS anahtar kareleri index.css'te. */}
      <div
        className={`fixed bottom-0 left-0 right-0 z-[70] min-h-11 border-t ${bg} backdrop-blur px-3 sm:px-4 py-2 flex items-center gap-2 sm:gap-3 ${
          critical ? "edge-alarm-blink" : ""
        }`}
        role="alert"
        aria-live="assertive"
      >
        <AlertTriangle size={18} className={`${accent} shrink-0`} />

        <div className="min-w-0 flex-1">
          <div className="flex items-center gap-2">
            <span className={`text-sm font-bold ${accent}`}>
              {unacked.length} UNACKNOWLEDGED ALARM{unacked.length !== 1 ? "S" : ""}
            </span>
            {worst && (
              <span className="text-xs text-slate-300 truncate">
                — {worst.ruleName}
                <span className="text-slate-400 font-mono ml-1.5">
                  {worst.valueAtTrigger.toFixed(1)} / {worst.thresholdValue.toFixed(1)}
                </span>
              </span>
            )}
          </div>
        </div>

        <button
          onClick={toggleAudio}
          title={audioOn ? "Sesli uyarıyı kapat" : "Sesli uyarıyı aç"}
          aria-label={audioOn ? "Disable alarm audio" : "Enable alarm audio"}
          className={`p-1.5 rounded hover:bg-black/30 shrink-0 ${audioOn ? accent : "text-slate-500"}`}
        >
          {audioOn ? <BellRing size={15} /> : <BellOff size={15} />}
        </button>

        <Link
          to="/app/alarms"
          className="text-xs text-slate-300 hover:text-white flex items-center gap-0.5 shrink-0"
        >
          Console <ChevronRight size={13} />
        </Link>

        <button
          onClick={ackAll}
          disabled={acking}
          className="flex items-center gap-1.5 px-3 py-1 rounded text-xs font-semibold bg-white/90 text-slate-900 hover:bg-white disabled:opacity-50 shrink-0"
        >
          <Check size={13} /> ACK ALL
        </button>
      </div>

      {/* Band içeriğin üstüne binmesin. */}
      <div className="h-11" />
    </>
  );
}
