#!/usr/bin/env python3
"""
EdgeGateway Factory Simulator — End-to-End IIoT Load Test
===========================================================
Generates 1,000+ simulated industrial sensor tags and publishes them
via MQTT to the EdgeGateway ingestion pipeline.

Usage:
    python3 factory_simulator.py [--host HOST] [--port PORT] [--tags N] [--rate HZ]

Architecture:
    MQTT (mosquitto) → MqttTestAdapter → Channel<TagValue> → DeadbandFilter
    → SQLiteBatchWriter → AlarmEngine → SignalR EdgeHub → DataSyncWorker
    → Prometheus Metrics

Requirements: paho-mqtt (pip install paho-mqtt)
"""

import argparse
import json
import math
import random
import signal
import sys
import time
from collections import defaultdict
from datetime import datetime, timezone

try:
    import paho.mqtt.client as mqtt
except ImportError:
    print("ERROR: paho-mqtt required. Install: pip install paho-mqtt")
    sys.exit(1)


# ---- Sensor Category Definitions (simulated plant equipment) ----

SENSOR_CATEGORIES = [
    {"prefix": "boiler",    "count": 200, "range": (80, 250),   "unit": "°C",  "desc": "Boiler Temperature"},
    {"prefix": "pump",      "count": 150, "range": (0, 3600),   "unit": "RPM", "desc": "Pump Speed"},
    {"prefix": "conveyor",  "count": 120, "range": (0, 15),     "unit": "m/s", "desc": "Conveyor Speed"},
    {"prefix": "pressure",  "count": 180, "range": (0, 100),    "unit": "bar", "desc": "Hydraulic Pressure"},
    {"prefix": "vibration", "count": 100, "range": (0, 50),     "unit": "mm/s","desc": "Vibration RMS"},
    {"prefix": "energy",    "count": 50,  "range": (0, 5000),   "unit": "kW",  "desc": "Energy Consumption"},
    {"prefix": "flow",      "count": 80,  "range": (0, 500),    "unit": "L/min","desc": "Flow Rate"},
    {"prefix": "tank_level", "count": 60, "range": (0, 100),    "unit": "%",   "desc": "Tank Level"},
    {"prefix": "ambient",   "count": 30,  "range": (-10, 55),   "unit": "°C",  "desc": "Ambient Temp"},
    {"prefix": "humidity",  "count": 30,  "range": (0, 100),    "unit": "%RH", "desc": "Relative Humidity"},
    {"prefix": "motor",     "count": 100, "range": (0, 1),      "unit": "BOOL","desc": "Motor Run Status"},
    {"prefix": "valve",     "count": 100, "range": (0, 100),    "unit": "%",   "desc": "Valve Position"},
    {"prefix": "ph",        "count": 20,  "range": (0, 14),     "unit": "pH",  "desc": "pH Level"},
    {"prefix": "do",        "count": 20,  "range": (0, 20),     "unit": "mg/L","desc": "Dissolved Oxygen"},
]

# Tags that will periodically spike (simulate alarm conditions)
SPIKE_TAGS = {
    "boiler_050": (300, 400),   # Boiler overheat
    "pressure_100": (120, 150), # Overpressure
    "vibration_010": (80, 120), # Critical vibration
    "tank_level_020": (105, 120), # Tank overflow
}


class FactorySimulator:
    """Main simulator that publishes 1000+ sensor values via MQTT."""

    def __init__(self, host="mosquitto", port=1883, num_tags=1000, rate_hz=10):
        self.host = host
        self.port = port
        self.num_tags = num_tags
        self.rate_hz = rate_hz
        self.interval = 1.0 / rate_hz

        # Generate tag definitions
        self.tags = self._generate_tags(num_tags)
        self.values: dict[str, float] = {}
        self.sequence = 0
        self.running = False

        # Stats
        self.messages_sent = 0
        self.start_time = 0.0
        self.errors = 0

        # MQTT client
        self.client = mqtt.Client(
            callback_api_version=mqtt.CallbackAPIVersion.VERSION2,
            client_id="factory-simulator",
            protocol=mqtt.MQTTv5,
        )
        self.client.on_connect = self._on_connect
        self.client.on_disconnect = self._on_disconnect
        self.client.on_publish = self._on_publish

    # ---- Tag generation ----

    def _generate_tags(self, count: int) -> list[dict]:
        """Generate `count` tags distributed across sensor categories."""
        tags = []
        total_weight = sum(c["count"] for c in SENSOR_CATEGORIES)

        for cat in SENSOR_CATEGORIES:
            # Scale category count proportionally
            cat_actual = max(1, int(cat["count"] * count / total_weight))
            lo, hi = cat["range"]
            for i in range(cat_actual):
                tag_id = f"{cat['prefix']}_{i:03d}"
                tags.append({
                    "tag_id": tag_id,
                    "prefix": cat["prefix"],
                    "range": (lo, hi),
                    "unit": cat["unit"],
                    "description": cat["desc"],
                    "baseline": (lo + hi) / 2,  # nominal operating value
                    "noise_std": (hi - lo) * 0.02,  # 2% of range as noise
                })

        # Trim to exact count
        return tags[:count]

    # ---- Signal generation (sine wave + noise + random walks) ----

    def _generate_value(self, tag: dict, elapsed: float) -> float:
        lo, hi = tag["range"]
        baseline = tag["baseline"]
        noise_std = tag["noise_std"]

        # Base value: sine wave oscillating around baseline
        amp = (hi - lo) * 0.15  # 15% amplitude
        period = 60 + hash(tag["tag_id"]) % 180  # 60-240 second period
        sine = amp * math.sin(2 * math.pi * elapsed / period)

        # Random walk (slow drift)
        drift = 5 * math.sin(2 * math.pi * elapsed / 3600)  # 1-hour cycle

        # Gaussian noise
        noise = random.gauss(0, noise_std)

        value = baseline + sine + drift + noise

        # Spike injection for alarm testing (1% chance per tick)
        if tag["tag_id"] in SPIKE_TAGS and random.random() < 0.01:
            spike_lo, spike_hi = SPIKE_TAGS[tag["tag_id"]]
            value = random.uniform(spike_lo, spike_hi)

        # Clamp
        return max(lo * 0.5, min(hi * 1.5, value))

    # ---- MQTT callbacks ----

    def _on_connect(self, client, userdata, flags, reason_code, properties):
        if reason_code == 0:
            print(f"[CONNECTED] MQTT broker at {self.host}:{self.port}")
        else:
            print(f"[ERROR] Connection failed: {reason_code}")

    def _on_disconnect(self, client, userdata, flags, reason_code, properties):
        if self.running:
            print(f"[DISCONNECTED] (code={reason_code}), will auto-reconnect")

    def _on_publish(self, client, userdata, mid, reason_code, properties):
        pass  # fire-and-forget for high throughput

    # ---- Main loop ----

    def start(self):
        """Connect and start the main publish loop."""
        print(f"\n{'='*60}")
        print(f"  EdgeGateway Factory Simulator v1.0")
        print(f"  Tags: {len(self.tags)} | Rate: {self.rate_hz} Hz | Target: {self.host}:{self.port}")
        print(f"{'='*60}\n")

        # Connect with retry
        max_retries = 10
        for attempt in range(1, max_retries + 1):
            try:
                self.client.connect(self.host, self.port, keepalive=30)
                break
            except Exception as e:
                print(f"[RETRY {attempt}/{max_retries}] Connection failed: {e}")
                time.sleep(3)
        else:
            print("[FATAL] Could not connect to MQTT broker.")
            sys.exit(1)

        self.client.loop_start()
        self.running = True
        self.start_time = time.time()

        # Main publishing loop
        try:
            batch_size = max(1, self.rate_hz // 5)  # send in small batches
            while self.running:
                loop_start = time.monotonic()

                # Select random subset of tags to simulate real-world sparse updates
                tags_to_publish = random.sample(self.tags, min(batch_size, len(self.tags)))
                elapsed = time.time() - self.start_time

                for tag in tags_to_publish:
                    value = self._generate_value(tag, elapsed)
                    self.values[tag["tag_id"]] = value
                    self.sequence += 1

                    # Publish as key=value (matches MqttTestAdapter parser)
                    payload = f"{tag['tag_id']}={value:.3f}"
                    topic = f"sensors/{tag['prefix']}/{tag['tag_id']}"

                    result = self.client.publish(topic, payload, qos=1)
                    if result.rc != mqtt.MQTT_ERR_SUCCESS:
                        self.errors += 1
                    else:
                        self.messages_sent += 1

                # Rate limiting
                elapsed_loop = time.monotonic() - loop_start
                sleep_time = self.interval - elapsed_loop
                if sleep_time > 0:
                    time.sleep(sleep_time)

                # Periodic stats
                if self.messages_sent % 5000 == 0:
                    uptime = time.time() - self.start_time
                    rate = self.messages_sent / uptime if uptime > 0 else 0
                    print(f"[STATS] Sent: {self.messages_sent} msgs | "
                          f"Rate: {rate:.1f} msg/s | "
                          f"Seq: {self.sequence} | "
                          f"Errors: {self.errors}")

        except KeyboardInterrupt:
            pass
        finally:
            self.stop()

    def stop(self):
        """Graceful shutdown."""
        self.running = False
        uptime = time.time() - self.start_time
        avg_rate = self.messages_sent / uptime if uptime > 0 else 0

        print(f"\n{'='*60}")
        print(f"  SIMULATOR STOPPED")
        print(f"  Total messages: {self.messages_sent}")
        print(f"  Avg rate:       {avg_rate:.1f} msg/s")
        print(f"  Errors:         {self.errors}")
        print(f"  Uptime:         {uptime:.1f}s")
        print(f"{'='*60}\n")

        # Send NDEATH (Sparkplug B style offline notification)
        try:
            death_payload = json.dumps({
                "status": "offline",
                "timestamp": int(time.time() * 1000),
                "reason": "shutdown",
                "stats": {
                    "total_messages": self.messages_sent,
                    "uptime_seconds": uptime,
                }
            })
            self.client.publish("spBv1.0/EdgeGateway/NDEATH/simulator", death_payload, qos=1)
        except Exception:
            pass

        self.client.loop_stop()
        self.client.disconnect()


def main():
    parser = argparse.ArgumentParser(
        description="EdgeGateway Industrial Simulator — Generates 1000+ sensor tags via MQTT"
    )
    parser.add_argument("--host", default="mosquitto", help="MQTT broker host (default: mosquitto)")
    parser.add_argument("--port", type=int, default=1883, help="MQTT broker port (default: 1883)")
    parser.add_argument("--tags", type=int, default=1000, help="Number of simulated tags (default: 1000)")
    parser.add_argument("--rate", type=float, default=10, help="Publish rate in Hz (default: 10)")
    args = parser.parse_args()

    sim = FactorySimulator(
        host=args.host,
        port=args.port,
        num_tags=args.tags,
        rate_hz=args.rate,
    )

    # Handle SIGTERM/SIGINT gracefully
    signal.signal(signal.SIGINT, lambda s, f: setattr(sim, "running", False))
    signal.signal(signal.SIGTERM, lambda s, f: setattr(sim, "running", False))

    sim.start()


if __name__ == "__main__":
    main()