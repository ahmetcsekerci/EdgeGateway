#!/usr/bin/env python3
"""
Unified Industrial Boiler & Water Treatment Plant simulator.

A single process that exposes ONE cohesive physical process model over three
industrial protocols simultaneously:

  • OPC UA  (asyncua)   — 21 PLC / process-automation tags   → opc.tcp://0.0.0.0:50000
  • Modbus TCP (stdlib) — 20 holding registers 40001..40020  → 0.0.0.0:5020
  • MQTT    (paho)      — 20 JSON telemetry topics            → published to the broker

Variables correlate physically: pump run signals raise flow, flow raises electrical
power, power/speed raise motor current, temperature and vibration; slow bearing wear
nudges vibration and bearing temperature up over time.
"""

import asyncio
import json
import math
import os
import random
import socket
import struct
import threading
import time
from datetime import datetime, timezone

from asyncua import Server, ua
import paho.mqtt.client as mqtt

from tag_catalog import TAGS, OPCUA_NS, by_protocol

OPCUA_PORT = int(os.environ.get("OPCUA_PORT", "50000"))
MODBUS_PORT = int(os.environ.get("MODBUS_PORT", "5020"))
MODBUS_UNIT_ID = int(os.environ.get("MODBUS_UNIT_ID", "1"))
MQTT_BROKER = os.environ.get("MQTT_BROKER", "mosquitto")
MQTT_PORT = int(os.environ.get("MQTT_PORT", "1883"))
TICK_SECONDS = float(os.environ.get("TICK_SECONDS", "1.0"))
OPCUA_SECURITY_CERT = os.environ.get("OPCUA_SECURITY_CERT", "")
OPCUA_SECURITY_KEY = os.environ.get("OPCUA_SECURITY_KEY", "")
OPCUA_QUALIFICATION_MODE = os.environ.get("OPCUA_QUALIFICATION_MODE", "false").lower() == "true"


# ══════════════════════════════════════ physics model ══════════════════════════════════════

class PlantModel:
    """Continuous-process model of the boiler + water-treatment plant."""

    def __init__(self):
        self.t = 0.0
        self.kwh = 12500.0
        self.dosing_total = 3400.0
        self.compressor_hours = 8123.0
        self.tk101 = 72.0
        self.tk201 = 65.0
        self.tk202 = 58.0
        self.acid = 78.0
        self.caustic = 71.0
        self.salt = 64.0
        self.wear = 0.0
        self.V = {}
        self.step(0.0)

    def step(self, dt=TICK_SECONDS):
        self.t += dt
        t = self.t
        n = lambda a: random.uniform(-a, a)

        demand = 0.55 + 0.32 * math.sin(t / 140.0) + 0.05 * math.sin(t / 23.0) + n(0.02)
        demand = max(0.05, min(0.98, demand))

        pump101 = demand > 0.12
        pump102 = demand > 0.82
        burner = demand > 0.10
        burner_mod = max(0.0, min(100.0, demand * 100 + n(1.5))) if burner else 0.0
        ro_run = self.tk202 < 92 and self.tk201 > 8
        pump201 = self.tk201 < 90
        pump202 = ro_run

        self.wear = min(1.5, self.wear + 0.00002)

        # Boiler
        temp = 20 + burner_mod / 100 * 158 + n(1.0)
        pressure = 1.0 + (temp - 20) / 158 * 8.8 + n(0.05)
        steam = (burner_mod / 100 * 24.0 * (0.95 + n(0.03))) if burner else 0.0
        valve101 = burner_mod
        valve102 = max(0.0, min(100.0, (80 - self.tk101) * 4 + 40))
        inflow = (12 if pump101 else 0) + (12 if pump102 else 0)
        self.tk101 = max(15.0, min(95.0, self.tk101 + (inflow - steam * 0.9) * dt / 30))

        # Electrical (Modbus)
        power = (18 + (28 if pump101 else 0) + (28 if pump102 else 0)
                 + (32 if pump202 else 0) + burner_mod / 100 * 12 + n(1.0))
        solar = max(0.0, 15 * math.sin((t / 600.0) + 1.2)) + n(0.3)
        power_net = max(2.0, power - solar * 0.4)
        voltage = 230 + n(1.5)
        pf = 0.95 + n(0.01)
        current = power_net * 1000 / (math.sqrt(3) * voltage * pf) if voltage > 0 else 0.0
        self.kwh += power_net * dt / 3600

        f101 = (48 + demand * 4 + n(0.3)) if pump101 else 0.0
        a101 = (26 + demand * 6 + n(0.5)) if pump101 else 0.0
        tp101 = (42 + f101 / 50 * 32 + self.wear * 8 + n(0.5)) if pump101 else (30 + n(0.5))
        f102 = (48 + demand * 3 + n(0.3)) if pump102 else 0.0
        a102 = (26 + demand * 5 + n(0.5)) if pump102 else 0.0
        f_ro = (46 + demand * 3 + n(0.3)) if pump202 else 0.0
        p_ro = (30 + demand * 4 + n(0.4)) if pump202 else 0.0
        o2 = max(1.0, 5.0 - burner_mod / 100 * 2.5 + n(0.2))
        stack_temp = 120 + burner_mod / 100 * 75 + n(1.5)
        self.dosing_total += 0.02 if ro_run else 0.0

        # Water treatment
        self.tk201 = max(5.0, min(98.0, self.tk201 + ((10 if pump201 else 0) - (8 if ro_run else 0)) * dt / 40))
        self.tk202 = max(5.0, min(98.0, self.tk202 + ((8 if ro_run else 0) - 6) * dt / 40))
        ph = 7.2 + 0.4 * math.sin(t / 90) + n(0.05)
        cond = 15 + 8 * (0 if ro_run else 1) + n(0.8)
        turb = max(0.1, 0.9 + 0.6 * math.sin(t / 70) + n(0.1))
        dose1 = (4 + demand * 3) if pump201 else 0.5
        dose2 = (3 + demand * 2) if ro_run else 0.3

        # MQTT vibration / environment
        vib101 = (2.0 + f101 / 50 * 1.8 + self.wear + n(0.15)) if pump101 else 0.15
        bt101 = tp101 + n(0.4)
        vib102 = (2.0 + f102 / 50 * 1.8 + self.wear + n(0.15)) if pump102 else 0.12
        bt102 = (40 + f102 / 50 * 30 + self.wear * 6 + n(0.4)) if pump102 else (28 + n(0.3))
        vib_ro = (2.2 + f_ro / 50 * 2.0 + self.wear + n(0.15)) if pump202 else 0.14
        bt_ro = (44 + f_ro / 50 * 30 + self.wear * 6 + n(0.4)) if pump202 else (29 + n(0.3))
        self.acid = max(10.0, self.acid - (0.02 if ro_run else 0.0))
        self.caustic = max(10.0, self.caustic - 0.015)
        self.salt = max(10.0, self.salt - 0.01)
        self.compressor_hours += dt / 3600

        self.V = {
            "TK101_Level": self.tk101, "TIC101_Temp": temp, "PIC101_Pressure": pressure,
            "FIC101_SteamFlow": steam, "PUMP101_Status": pump101, "PUMP102_Status": pump102,
            "VALVE101_Pos": valve101, "VALVE102_Pos": valve102, "BURNER1_Status": burner,
            "BURNER1_Modulation": burner_mod, "TK201_RawWaterLevel": self.tk201,
            "TK202_TreatedWaterLevel": self.tk202, "PUMP201_Status": pump201,
            "PUMP202_Status": pump202, "AIT201_pH": ph, "AIT202_Conductivity": cond,
            "AIT203_Turbidity": turb, "DOSING1_Rate": dose1, "DOSING2_Rate": dose2,
            "ESDH101_EmergencyStop": False, "GAS_DETECTOR_CH4": False,
            "EM_VOLTAGE_L1": voltage, "EM_CURRENT_TOTAL": current, "EM_ACTIVE_POWER": power_net,
            "EM_POWER_FACTOR": pf, "EM_TOTAL_KWH": self.kwh, "VFD_PUMP101_FREQ": f101,
            "VFD_PUMP101_AMPS": a101, "VFD_PUMP101_TEMP": tp101, "VFD_PUMP102_FREQ": f102,
            "VFD_PUMP102_AMPS": a102, "VFD_ROPUMP_FREQ": f_ro, "VFD_ROPUMP_POWER": p_ro,
            "FM_STEAM_HEADER": steam,
            "DP_FEEDWATER_LINE": 3.5 + (1.2 if pump101 else 0) + n(0.1),
            "PT_RO_FEED": (15.5 + n(0.2)) if pump202 else 0.2,
            "PT_RO_CONCENTRATE": (14.2 + n(0.2)) if pump202 else 0.1,
            "ANALYZER_FLUE_O2": o2, "TT_FLUE_STACK": stack_temp,
            "METER_DOSING_TOTAL": self.dosing_total, "SOLAR_AUX_POWER": solar,
            "pump101_vibration_rms": vib101, "pump101_bearing_temp": bt101,
            "pump102_vibration_rms": vib102, "pump102_bearing_temp": bt102,
            "ro_pump_vibration_rms": vib_ro, "ro_pump_bearing_temp": bt_ro,
            "boiler_room_temp": 24 + burner_mod / 100 * 14 + n(0.3),
            "boiler_room_humidity": 42 + n(2), "water_lab_temp": 21 + n(0.4),
            "water_lab_humidity": 45 + n(2), "chemical_acid_level": self.acid,
            "chemical_caustic_level": self.caustic, "salt_silo_level": self.salt,
            "air_compressor_pressure": 6.8 + 0.6 * math.sin(t / 40) + n(0.1),
            "air_compressor_run_hours": self.compressor_hours,
            "chiller_temp_in": 12 + 2 * math.sin(t / 100) + n(0.2),
            "chiller_temp_out": 8 + 2 * math.sin(t / 100) + n(0.2),
            "chiller_cop": max(2.0, 4.5 - power_net / 200 + n(0.1)),
            "stack_co2_ppm": 400 + burner_mod / 100 * 900 + n(20),
            "stack_dust_opacity": max(1.0, burner_mod / 100 * 8 + n(0.5)),
        }
        return self.V


# ══════════════════════════════════════ Modbus TCP server (stdlib) ══════════════════════════

MODBUS_TAGS = by_protocol("modbus")
_regs_lock = threading.Lock()
_holding = [0] * 20  # 40001..40020 → offset 0..19


def _update_holding(V):
    with _regs_lock:
        for i, t in enumerate(MODBUS_TAGS):
            eng = float(V.get(t["key"], 0.0))
            raw = int(round(eng / t.get("scale", 1.0)))
            _holding[i] = max(0, min(65535, raw))


class _ModbusHandler(threading.Thread):
    """One connection; answers Read Holding Registers (0x03)."""

    def __init__(self, conn, addr):
        super().__init__(daemon=True)
        self.conn = conn
        self.addr = addr

    def run(self):
        try:
            while True:
                header = self._recv_exact(7)
                if not header:
                    break
                tid, pid, length, unit = struct.unpack(">HHHB", header)
                body = self._recv_exact(length - 1)
                if not body:
                    break
                func = body[0]
                if func == 0x03 and len(body) >= 5:
                    start, count = struct.unpack(">HH", body[1:5])
                    resp = self._read_holding(start, count)
                else:
                    resp = struct.pack(">BB", func | 0x80, 0x01)  # illegal function
                pkt = struct.pack(">HHHB", tid, pid, len(resp) + 1, unit) + resp
                self.conn.sendall(pkt)
        except (ConnectionError, OSError):
            pass
        finally:
            try:
                self.conn.close()
            except OSError:
                pass

    def _recv_exact(self, count):
        buf = b""
        while len(buf) < count:
            chunk = self.conn.recv(count - len(buf))
            if not chunk:
                return None
            buf += chunk
        return buf

    def _read_holding(self, start, count):
        if count < 1 or count > 125 or start + count > len(_holding):
            # Illegal data address for out-of-range reads (like a real device).
            return struct.pack(">BB", 0x83, 0x02)
        with _regs_lock:
            vals = _holding[start:start + count]
        payload = b"".join(struct.pack(">H", v) for v in vals)
        return struct.pack(">BB", 0x03, len(payload)) + payload


def _modbus_server_thread():
    srv = socket.socket(socket.AF_INET, socket.SOCK_STREAM)
    srv.setsockopt(socket.SOL_SOCKET, socket.SO_REUSEADDR, 1)
    srv.bind(("0.0.0.0", MODBUS_PORT))
    srv.listen(8)
    print(f"[modbus] listening on 0.0.0.0:{MODBUS_PORT} ({len(MODBUS_TAGS)} registers)", flush=True)
    while True:
        try:
            conn, addr = srv.accept()
            _ModbusHandler(conn, addr).start()
        except OSError:
            time.sleep(0.5)


# ══════════════════════════════════════ MQTT publisher (paho) ══════════════════════════════

MQTT_TAGS = by_protocol("mqtt")


class MqttPublisher:
    def __init__(self):
        self.client = mqtt.Client(client_id="plant-simulator")
        self.connected = False
        self.client.on_connect = self._on_connect
        self.client.on_disconnect = self._on_disconnect

    def _on_connect(self, *args):
        self.connected = True
        print(f"[mqtt] connected to {MQTT_BROKER}:{MQTT_PORT}", flush=True)

    def _on_disconnect(self, *args):
        self.connected = False

    def start(self):
        # Non-blocking: retry the broker connection in a background thread so the
        # OPC UA and Modbus servers come up immediately regardless of broker readiness.
        threading.Thread(target=self._connect_loop, daemon=True).start()

    def _connect_loop(self):
        while True:
            try:
                self.client.connect(MQTT_BROKER, MQTT_PORT, keepalive=30)
                self.client.loop_start()
                return
            except OSError:
                print(f"[mqtt] broker {MQTT_BROKER}:{MQTT_PORT} not ready, retrying…", flush=True)
                time.sleep(2)

    def publish(self, V):
        if not self.connected:
            return
        ts = datetime.now(timezone.utc).isoformat()
        for t in MQTT_TAGS:
            payload = json.dumps({
                "value": round(float(V.get(t["key"], 0.0)), 3),
                "unit": t["unit"],
                "ts": ts,
            })
            # Retained so discovery sees the last value whenever its window opens.
            self.client.publish(t["tag_id"], payload, qos=0, retain=True)


# ══════════════════════════════════════ OPC UA server (asyncua) ═════════════════════════════

OPCUA_TAGS = by_protocol("opcua")


async def run():
    model = PlantModel()

    # Start Modbus + MQTT first (independent of asyncio).
    _update_holding(model.V)
    threading.Thread(target=_modbus_server_thread, daemon=True).start()
    publisher = MqttPublisher()
    publisher.start()

    # OPC UA server.
    server = Server()
    await server.init()
    if OPCUA_QUALIFICATION_MODE:
        # Isolated qualification-only write path. The normal simulator remains
        # anonymous read-only and production never includes this service.
        server.allow_remote_admin = True
    server.set_endpoint(f"opc.tcp://0.0.0.0:{OPCUA_PORT}/")
    server.set_server_name("EdgeGateway Plant Simulator")
    if OPCUA_SECURITY_CERT and OPCUA_SECURITY_KEY:
        await server.load_certificate(OPCUA_SECURITY_CERT, format="PEM")
        await server.load_private_key(OPCUA_SECURITY_KEY, format="PEM")
        server.set_security_policy([ua.SecurityPolicyType.Basic256Sha256_SignAndEncrypt])
    else:
        server.set_security_policy([ua.SecurityPolicyType.NoSecurity])
    idx = await server.register_namespace(OPCUA_NS)

    objects = server.nodes.objects
    nodes = {}
    for t in OPCUA_TAGS:
        nid = ua.NodeId(t["tag_id"], idx)  # string identifier → ns=2;s=<tag_id>
        if t["dtype"] == "bool":
            var = await objects.add_variable(nid, t["tag_id"], bool(model.V[t["key"]]),
                                             varianttype=ua.VariantType.Boolean)
        else:
            var = await objects.add_variable(nid, t["tag_id"], float(model.V[t["key"]]),
                                             varianttype=ua.VariantType.Double)
        await var.set_writable(False)
        nodes[t["key"]] = var

    qualification_node = None
    if OPCUA_QUALIFICATION_MODE:
        qualification_node = await objects.add_variable(
            ua.NodeId("QualificationSetpoint", idx), "QualificationSetpoint", 1.0,
            varianttype=ua.VariantType.Double)
        await qualification_node.set_writable(True)
        await server.historize_node_data_change(qualification_node)

    print(f"[opcua] endpoint opc.tcp://0.0.0.0:{OPCUA_PORT}/ ns={idx} "
          f"({len(OPCUA_TAGS)} process variables; secure={bool(OPCUA_SECURITY_CERT)})", flush=True)

    async with server:
        print(f"[plant] simulator online — 61 tags streaming "
              f"({len(OPCUA_TAGS)} OPC UA / {len(MODBUS_TAGS)} Modbus / {len(MQTT_TAGS)} MQTT)",
              flush=True)
        while True:
            V = model.step()
            # OPC UA
            for t in OPCUA_TAGS:
                val = V[t["key"]]
                try:
                    await nodes[t["key"]].write_value(
                        bool(val) if t["dtype"] == "bool" else float(val))
                except Exception as exc:  # keep the loop alive
                    print(f"[opcua] write {t['tag_id']} failed: {exc}", flush=True)
            # Modbus + MQTT
            _update_holding(V)
            publisher.publish(V)
            await asyncio.sleep(TICK_SECONDS)


if __name__ == "__main__":
    print("[plant] Unified Boiler & Water-Treatment Plant simulator starting…", flush=True)
    try:
        asyncio.run(run())
    except KeyboardInterrupt:
        print("[plant] shutting down", flush=True)
