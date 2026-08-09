# syntax=docker/dockerfile:1
# Unified Industrial Boiler & Water Treatment Plant simulator.
# One process serving OPC UA (asyncua) + Modbus TCP (stdlib) + MQTT (paho).
FROM python:3.12-slim

WORKDIR /sim

# Pinned for reproducibility. paho-mqtt < 2.0 keeps the classic Client(client_id=...) API.
RUN pip install --no-cache-dir "asyncua==1.1.5" "paho-mqtt==1.6.1"

COPY tag_catalog.py plant_simulator.py ./

EXPOSE 50000 5020

# A lightweight liveness probe: the OPC UA TCP port must be accepting connections.
HEALTHCHECK --interval=15s --timeout=5s --retries=5 --start-period=20s \
    CMD python -c "import socket,sys; s=socket.socket(); s.settimeout(3); \
sys.exit(0) if s.connect_ex(('127.0.0.1',50000))==0 else sys.exit(1)"

CMD ["python", "-u", "plant_simulator.py"]
