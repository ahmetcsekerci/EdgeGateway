#!/usr/bin/env python3
"""
EdgeGateway — Lightweight Modbus TCP slave simulator (stdlib only).

Neden bağımlılıksız (pymodbus yok):
  Bu simülatör, kaynak imaj çekmek dışında hiçbir ağ erişimi gerektirmeden
  (pip/pypi yok) çalışmalıdır. Bu yüzden Modbus TCP çerçevesi doğrudan
  socket + struct ile, minimal ama doğru biçimde uygulanmıştır.

Desteklenen fonksiyon kodları:
  0x01 Read Coils
  0x02 Read Discrete Inputs
  0x03 Read Holding Registers   (Tag Discovery bunu tarar)
  0x04 Read Input Registers
  0x06 Write Single Register     (kontrol testleri için)
  0x10 Write Multiple Registers

Register haritası endüstriyel bir kazan dairesi sürecini taklit eder ve
değerler zamanla gerçekçi biçimde değişir. Holding register 40001+ofset
gösterimiyle adreslenir (discovery ofset = reg-40001 kullanır).
"""

import math
import os
import random
import socket
import struct
import threading
import time

HOST = "0.0.0.0"
PORT = int(os.environ.get("MODBUS_PORT", "5020"))
UNIT_ID = int(os.environ.get("MODBUS_UNIT_ID", "1"))

# Kaç register/coil sunulacağı. Bu aralığın DIŞINDAKİ adresler
# IllegalDataAddress (0x02) döndürür — gerçek bir cihaz gibi.
HR_COUNT = 32   # holding registers (offset 0..31)
IR_COUNT = 16   # input registers
COIL_COUNT = 16
DI_COUNT = 16

# --- Paylaşılan veri deposu (thread-safe) ---
_lock = threading.Lock()
holding = [0] * HR_COUNT
inputreg = [0] * IR_COUNT
coils = [False] * COIL_COUNT
discretes = [False] * DI_COUNT

# Register etiketleri (yalnızca başlangıç log'u için — anlamı belgeler).
HR_LABELS = {
    0: "Boiler Temperature (x10 degC)",
    1: "Tank Level (%)",
    2: "Pump State (0/1)",
    3: "Flow Rate (x10 L/min)",
    4: "Header Pressure (x100 bar)",
    5: "Motor Speed (RPM)",
    6: "Control Valve Position (%)",
    7: "Vibration (x100 mm/s)",
    8: "Feedwater Temperature (x10 degC)",
    9: "Stack Temperature (degC)",
    10: "O2 Trim (x10 %)",
    11: "Fuel Flow (x10 m3/h)",
}


def _clamp(v, lo, hi):
    return max(lo, min(hi, int(round(v))))


def simulate():
    """Süreç değerlerini periyodik olarak günceller (gerçekçi dalgalanma)."""
    t = 0.0
    while True:
        with _lock:
            # Kazan sıcaklığı: 70..80 °C bandında salınım (x10 olarak saklanır).
            holding[0] = _clamp((74.5 + 3.5 * math.sin(t / 12.0) + random.uniform(-0.4, 0.4)) * 10, 0, 65535)
            # Tank seviyesi: yavaş üçgen dalga 20..90 %.
            holding[1] = _clamp(55 + 35 * math.sin(t / 30.0), 0, 100)
            # Pompa durumu: seviye 30'un altına düşünce çalışır.
            pump_on = holding[1] < 40 or (holding[1] < 70 and coils[0])
            holding[2] = 1 if pump_on else 0
            coils[0] = pump_on
            # Debi: pompa çalışıyorsa 80..140 L/min, değilse ~0 (x10).
            base_flow = random.uniform(80, 140) if pump_on else random.uniform(0, 3)
            holding[3] = _clamp(base_flow * 10, 0, 65535)
            # Basınç: 3.5..6.5 bar (x100).
            holding[4] = _clamp((5.0 + 1.3 * math.sin(t / 8.0)) * 100, 0, 65535)
            # Motor RPM.
            holding[5] = _clamp(1480 + 40 * math.sin(t / 5.0) if pump_on else 0, 0, 65535)
            # Vana pozisyonu %.
            holding[6] = _clamp(50 + 45 * math.sin(t / 18.0), 0, 100)
            # Titreşim (x100).
            holding[7] = _clamp((2.2 + 1.0 * abs(math.sin(t / 6.0))) * 100 if pump_on else 20, 0, 65535)
            holding[8] = _clamp((45 + 5 * math.sin(t / 20.0)) * 10, 0, 65535)
            holding[9] = _clamp(180 + 25 * math.sin(t / 9.0), 0, 65535)
            holding[10] = _clamp((3.0 + 1.5 * math.sin(t / 7.0)) * 10, 0, 65535)
            holding[11] = _clamp((12 + 4 * math.sin(t / 11.0)) * 10, 0, 65535)
            # Kalan holding register'lar sayaç/sabit.
            for i in range(12, HR_COUNT):
                holding[i] = (holding[i] + 1) % 1000

            # Input register'lar: salt-okunur sensörler.
            for i in range(IR_COUNT):
                inputreg[i] = _clamp(100 + 50 * math.sin((t + i) / 10.0), 0, 65535)

            # Coils / discrete inputs.
            coils[1] = holding[0] > 780          # yüksek sıcaklık alarmı
            coils[2] = holding[4] > 620          # yüksek basınç alarmı
            discretes[0] = holding[1] > 85       # tank yüksek seviye limiti
            discretes[1] = holding[1] < 25       # tank düşük seviye limiti
            discretes[2] = pump_on

        t += 1.0
        time.sleep(1.0)


def read_bits(store, start, count):
    if start < 0 or start + count > len(store):
        return None
    return store[start:start + count]


def read_regs(store, start, count):
    if start < 0 or start + count > len(store):
        return None
    return store[start:start + count]


def pack_bits(bits):
    """Bit listesini Modbus byte dizisine paketler (LSB first)."""
    nbytes = (len(bits) + 7) // 8
    out = bytearray(nbytes)
    for i, b in enumerate(bits):
        if b:
            out[i // 8] |= 1 << (i % 8)
    return bytes(out)


def handle_pdu(unit, pdu):
    """Bir Modbus PDU'sunu işler ve yanıt PDU'su döndürür."""
    if len(pdu) < 1:
        return None
    fc = pdu[0]

    def exc(code):
        return struct.pack(">BB", fc | 0x80, code)

    try:
        if fc in (0x01, 0x02, 0x03, 0x04):
            if len(pdu) < 5:
                return exc(0x03)  # IllegalDataValue
            start, count = struct.unpack(">HH", pdu[1:5])
            if count < 1 or count > 125:
                return exc(0x03)

            with _lock:
                if fc == 0x03:
                    vals = read_regs(holding, start, count)
                elif fc == 0x04:
                    vals = read_regs(inputreg, start, count)
                elif fc == 0x01:
                    vals = read_bits(coils, start, count)
                else:
                    vals = read_bits(discretes, start, count)

            if vals is None:
                return exc(0x02)  # IllegalDataAddress

            if fc in (0x03, 0x04):
                body = b"".join(struct.pack(">H", v & 0xFFFF) for v in vals)
                return struct.pack(">BB", fc, len(body)) + body
            else:
                body = pack_bits(vals)
                return struct.pack(">BB", fc, len(body)) + body

        if fc == 0x06:  # Write Single Register
            if len(pdu) < 5:
                return exc(0x03)
            addr, value = struct.unpack(">HH", pdu[1:5])
            with _lock:
                if addr >= HR_COUNT:
                    return exc(0x02)
                holding[addr] = value & 0xFFFF
            return pdu[:5]  # echo

        if fc == 0x10:  # Write Multiple Registers
            if len(pdu) < 6:
                return exc(0x03)
            addr, count, bytecount = struct.unpack(">HHB", pdu[1:6])
            with _lock:
                if addr + count > HR_COUNT:
                    return exc(0x02)
                for i in range(count):
                    holding[addr + i] = struct.unpack(">H", pdu[6 + i * 2:8 + i * 2])[0]
            return struct.pack(">BHH", fc, addr, count)

        return exc(0x01)  # IllegalFunction
    except Exception:
        return exc(0x04)  # SlaveDeviceFailure


def handle_client(conn, addr):
    conn.settimeout(60)
    try:
        buf = b""
        while True:
            chunk = conn.recv(1024)
            if not chunk:
                break
            buf += chunk
            # MBAP başlığı 7 bayt: txid(2) proto(2) length(2) unit(1)
            while len(buf) >= 7:
                txid, proto, length = struct.unpack(">HHH", buf[:6])
                total = 6 + length
                if len(buf) < total:
                    break  # tam çerçeve gelmedi
                unit = buf[6]
                pdu = buf[7:total]
                buf = buf[total:]

                resp_pdu = handle_pdu(unit, pdu)
                if resp_pdu is None:
                    continue
                resp = struct.pack(">HHHB", txid, 0, len(resp_pdu) + 1, unit) + resp_pdu
                conn.sendall(resp)
    except (socket.timeout, ConnectionError, OSError):
        pass
    finally:
        try:
            conn.close()
        except OSError:
            pass


def main():
    threading.Thread(target=simulate, daemon=True).start()

    srv = socket.socket(socket.AF_INET, socket.SOCK_STREAM)
    srv.setsockopt(socket.SOL_SOCKET, socket.SO_REUSEADDR, 1)
    srv.bind((HOST, PORT))
    srv.listen(16)

    print(f"[modbus-sim] Modbus TCP slave listening on {HOST}:{PORT} (unit {UNIT_ID})", flush=True)
    print(f"[modbus-sim] {HR_COUNT} holding registers @ 40001.., {IR_COUNT} input regs, "
          f"{COIL_COUNT} coils, {DI_COUNT} discrete inputs", flush=True)
    for off, label in HR_LABELS.items():
        print(f"[modbus-sim]   HR{40001 + off} = {label}", flush=True)

    while True:
        conn, addr = srv.accept()
        threading.Thread(target=handle_client, args=(conn, addr), daemon=True).start()


if __name__ == "__main__":
    main()
