#!/bin/sh
# =====================================================
# EdgeGateway — MQTT telemetri yayıncısı (mosquitto_pub tabanlı)
#
# Bağımlılıksızdır: eclipse-mosquitto imajının içindeki mosquitto_pub'ı
# kullanır, ek imaj/pip gerektirmez.
#
# Yayınlar:
#   • sensors/line1/*   — düz sayısal değerler (gateway 'sensors/#' aboneliği
#                          bunları canlı olarak alır; discovery 'double' tag üretir)
#   • edge/telemetry/*  — JSON payload (discovery 'string' tag üretir)
#   • spBv1.0/...        — Sparkplug B tarzı konu (yayın gösterimi)
#
# Değerler her döngüde gerçekçi biçimde değişir. Retained (-r) yayınlanır ki
# discovery penceresi ne zaman açılırsa açılsın son değeri hemen görsün.
# =====================================================
set -eu

BROKER="${MQTT_BROKER:-mosquitto}"
PORT="${MQTT_PORT:-1883}"
INTERVAL="${PUBLISH_INTERVAL:-2}"

echo "[mqtt-sim] publishing to ${BROKER}:${PORT} every ${INTERVAL}s"

# Broker hazır olana kadar bekle (mosquitto başlamadan önce başlayabiliriz).
until mosquitto_pub -h "$BROKER" -p "$PORT" -t "sensors/_sim/online" -m "1" 2>/dev/null; do
  echo "[mqtt-sim] waiting for broker ${BROKER}:${PORT} ..."
  sleep 2
done
echo "[mqtt-sim] broker reachable, starting telemetry loop"

pub() {  # topic value  (retained)
  mosquitto_pub -h "$BROKER" -p "$PORT" -r -t "$1" -m "$2" 2>/dev/null || true
}

n=0
while true; do
  # awk ile sinüzoidal / rastgele süreç değerleri (float).
  vals=$(awk -v n="$n" 'BEGIN {
    srand(n);
    pi = 3.14159265;
    boiler = 74.5 + 3.5*sin(n/12.0) + (rand()-0.5)*0.8;
    tank   = 55 + 35*sin(n/30.0);
    pump   = (tank < 40) ? 1 : 0;
    flow   = (pump==1) ? (80 + 60*rand()) : (rand()*3);
    press  = 5.0 + 1.3*sin(n/8.0);
    powerkw= 120 + 40*sin(n/10.0) + rand()*5;
    rpm    = (pump==1) ? (1480 + 40*sin(n/5.0)) : 0;
    printf "%.2f %.1f %d %.1f %.2f %.1f %d", boiler, tank, pump, flow, press, powerkw, rpm;
  }')
  set -- $vals
  boiler=$1; tank=$2; pump=$3; flow=$4; press=$5; powerkw=$6; rpm=$7

  # Düz sayısal leaf topic'ler (gateway bunları canlı yer).
  pub "sensors/line1/boiler_temp" "$boiler"
  pub "sensors/line1/tank_level"  "$tank"
  pub "sensors/line1/pump_state"  "$pump"
  pub "sensors/line1/flow_rate"   "$flow"
  pub "sensors/line1/pressure"    "$press"
  pub "sensors/energy/power_kw"   "$powerkw"
  pub "sensors/line1/motor_rpm"   "$rpm"

  # JSON kompozit telemetri (discovery bunu 'string' tag olarak keşfeder).
  ts=$(date -u +%Y-%m-%dT%H:%M:%SZ)
  pub "edge/telemetry/sensor1" "{\"ts\":\"$ts\",\"boiler\":$boiler,\"tank\":$tank,\"pump\":$pump}"

  # Sparkplug B tarzı konu (gerçek Sparkplug kodlaması değil; yayın gösterimi).
  pub "spBv1.0/PlantA/DDATA/EdgeNode1/Line1" "{\"metrics\":[{\"name\":\"BoilerTemp\",\"value\":$boiler},{\"name\":\"Flow\",\"value\":$flow}]}"

  n=$((n + 1))
  sleep "$INTERVAL"
done
