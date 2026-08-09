#!/usr/bin/env python3
"""
Unified Industrial Boiler & Water Treatment Plant — canonical tag catalog.

Single source of truth for all 61 interconnected tags, shared by:
  • plant_simulator.py   (OPC UA / Modbus / MQTT servers + physics model)
  • ../../tools/gen_register_map.py   → docs/modbus_register_map.json
  • ../../tools/gen_excel_template.py → docs/Plant_Tag_Master_Import.xlsx

Each entry's ``key`` is the physics-model variable name produced by PlantModel;
``tag_id``/``address`` are what the EdgeGateway stores and reads.
"""

# protocol: "opcua" | "modbus" | "mqtt"
# For modbus, ``scale`` maps raw register → engineering value (eng = raw * scale).
TAGS = [
    # ─────────────── OPC UA (PLC / Process Automation) — 21 tags ───────────────
    dict(key="TK101_Level", protocol="opcua", tag_id="Plant.Boiler1.TK101_Level",
         desc="Feedwater Tank 101 Level", unit="%", dtype="float", vmin=0, vmax=100),
    dict(key="TIC101_Temp", protocol="opcua", tag_id="Plant.Boiler1.TIC101_Temp",
         desc="Steam Boiler 1 Temperature", unit="degC", dtype="float", vmin=20, vmax=180),
    dict(key="PIC101_Pressure", protocol="opcua", tag_id="Plant.Boiler1.PIC101_Pressure",
         desc="Steam Header Pressure", unit="bar", dtype="float", vmin=1.0, vmax=10.0),
    dict(key="FIC101_SteamFlow", protocol="opcua", tag_id="Plant.Boiler1.FIC101_SteamFlow",
         desc="Steam Flow Rate", unit="t/h", dtype="float", vmin=0, vmax=25.0),
    dict(key="PUMP101_Status", protocol="opcua", tag_id="Plant.Boiler1.PUMP101_Status",
         desc="Feedwater Pump 1 Run Signal", unit="", dtype="bool", vmin=0, vmax=1),
    dict(key="PUMP102_Status", protocol="opcua", tag_id="Plant.Boiler1.PUMP102_Status",
         desc="Feedwater Pump 2 Run Signal", unit="", dtype="bool", vmin=0, vmax=1),
    dict(key="VALVE101_Pos", protocol="opcua", tag_id="Plant.Boiler1.VALVE101_Pos",
         desc="Steam Control Valve Position", unit="%", dtype="float", vmin=0, vmax=100),
    dict(key="VALVE102_Pos", protocol="opcua", tag_id="Plant.Boiler1.VALVE102_Pos",
         desc="Feedwater Valve Position", unit="%", dtype="float", vmin=0, vmax=100),
    dict(key="BURNER1_Status", protocol="opcua", tag_id="Plant.Boiler1.BURNER1_Status",
         desc="Main Burner Active", unit="", dtype="bool", vmin=0, vmax=1),
    dict(key="BURNER1_Modulation", protocol="opcua", tag_id="Plant.Boiler1.BURNER1_Modulation",
         desc="Burner Firing Rate", unit="%", dtype="float", vmin=0, vmax=100),
    dict(key="TK201_RawWaterLevel", protocol="opcua", tag_id="Plant.WaterTreatment.TK201_RawWaterLevel",
         desc="Raw Water Tank Level", unit="%", dtype="float", vmin=0, vmax=100),
    dict(key="TK202_TreatedWaterLevel", protocol="opcua", tag_id="Plant.WaterTreatment.TK202_TreatedWaterLevel",
         desc="Permeate Tank Level", unit="%", dtype="float", vmin=0, vmax=100),
    dict(key="PUMP201_Status", protocol="opcua", tag_id="Plant.WaterTreatment.PUMP201_Status",
         desc="Raw Water Intake Pump Run", unit="", dtype="bool", vmin=0, vmax=1),
    dict(key="PUMP202_Status", protocol="opcua", tag_id="Plant.WaterTreatment.PUMP202_Status",
         desc="RO High Pressure Pump Run", unit="", dtype="bool", vmin=0, vmax=1),
    dict(key="AIT201_pH", protocol="opcua", tag_id="Plant.WaterTreatment.AIT201_pH",
         desc="Raw Water pH Sensor", unit="pH", dtype="float", vmin=6.5, vmax=8.5),
    dict(key="AIT202_Conductivity", protocol="opcua", tag_id="Plant.WaterTreatment.AIT202_Conductivity",
         desc="RO Permeate Conductivity", unit="uS/cm", dtype="float", vmin=5, vmax=50),
    dict(key="AIT203_Turbidity", protocol="opcua", tag_id="Plant.WaterTreatment.AIT203_Turbidity",
         desc="Raw Water Turbidity", unit="NTU", dtype="float", vmin=0.1, vmax=5.0),
    dict(key="DOSING1_Rate", protocol="opcua", tag_id="Plant.WaterTreatment.DOSING1_Rate",
         desc="Coagulant Dosing Rate", unit="L/h", dtype="float", vmin=0, vmax=10),
    dict(key="DOSING2_Rate", protocol="opcua", tag_id="Plant.WaterTreatment.DOSING2_Rate",
         desc="Acid Dosing Rate", unit="L/h", dtype="float", vmin=0, vmax=10),
    dict(key="ESDH101_EmergencyStop", protocol="opcua", tag_id="Plant.Safety.ESDH101_EmergencyStop",
         desc="Plant Safety Interlock ESD", unit="", dtype="bool", vmin=0, vmax=1),
    dict(key="GAS_DETECTOR_CH4", protocol="opcua", tag_id="Plant.Safety.GAS_DETECTOR_CH4",
         desc="Boiler House Methane Alarm", unit="", dtype="bool", vmin=0, vmax=1),

    # ─────────────── Modbus TCP (Holding Registers 40001..40020) — 20 tags ───────────────
    dict(key="EM_VOLTAGE_L1", protocol="modbus", reg=40001, tag_id="EM_VOLTAGE_L1",
         desc="Main Switchboard L1 Voltage", unit="V", dtype="uint16", scale=0.1, vmin=0, vmax=300),
    dict(key="EM_CURRENT_TOTAL", protocol="modbus", reg=40002, tag_id="EM_CURRENT_TOTAL",
         desc="Total Plant Current", unit="A", dtype="uint16", scale=0.1, vmin=0, vmax=400),
    dict(key="EM_ACTIVE_POWER", protocol="modbus", reg=40003, tag_id="EM_ACTIVE_POWER",
         desc="Active Power Consumption", unit="kW", dtype="uint16", scale=0.1, vmin=0, vmax=200),
    dict(key="EM_POWER_FACTOR", protocol="modbus", reg=40004, tag_id="EM_POWER_FACTOR",
         desc="Main Switchboard Power Factor", unit="", dtype="uint16", scale=0.01, vmin=0, vmax=1),
    dict(key="EM_TOTAL_KWH", protocol="modbus", reg=40005, tag_id="EM_TOTAL_KWH",
         desc="Cumulative Energy Consumed", unit="kWh", dtype="uint16", scale=1.0, vmin=0, vmax=65535),
    dict(key="VFD_PUMP101_FREQ", protocol="modbus", reg=40006, tag_id="VFD_PUMP101_FREQ",
         desc="Feedwater Pump 1 VFD Speed", unit="Hz", dtype="uint16", scale=0.01, vmin=0, vmax=60),
    dict(key="VFD_PUMP101_AMPS", protocol="modbus", reg=40007, tag_id="VFD_PUMP101_AMPS",
         desc="Feedwater Pump 1 Current", unit="A", dtype="uint16", scale=0.1, vmin=0, vmax=60),
    dict(key="VFD_PUMP101_TEMP", protocol="modbus", reg=40008, tag_id="VFD_PUMP101_TEMP",
         desc="Feedwater Pump 1 Motor Temp", unit="degC", dtype="uint16", scale=0.1, vmin=0, vmax=120),
    dict(key="VFD_PUMP102_FREQ", protocol="modbus", reg=40009, tag_id="VFD_PUMP102_FREQ",
         desc="Feedwater Pump 2 VFD Speed", unit="Hz", dtype="uint16", scale=0.01, vmin=0, vmax=60),
    dict(key="VFD_PUMP102_AMPS", protocol="modbus", reg=40010, tag_id="VFD_PUMP102_AMPS",
         desc="Feedwater Pump 2 Current", unit="A", dtype="uint16", scale=0.1, vmin=0, vmax=60),
    dict(key="VFD_ROPUMP_FREQ", protocol="modbus", reg=40011, tag_id="VFD_ROPUMP_FREQ",
         desc="RO High Pressure Pump VFD Speed", unit="Hz", dtype="uint16", scale=0.01, vmin=0, vmax=60),
    dict(key="VFD_ROPUMP_POWER", protocol="modbus", reg=40012, tag_id="VFD_ROPUMP_POWER",
         desc="RO High Pressure Pump Power", unit="kW", dtype="uint16", scale=0.1, vmin=0, vmax=60),
    dict(key="FM_STEAM_HEADER", protocol="modbus", reg=40013, tag_id="FM_STEAM_HEADER",
         desc="Electromagnetic Flow Meter", unit="t/h", dtype="uint16", scale=0.1, vmin=0, vmax=30),
    dict(key="DP_FEEDWATER_LINE", protocol="modbus", reg=40014, tag_id="DP_FEEDWATER_LINE",
         desc="Feedwater Line Differential Pressure", unit="bar", dtype="uint16", scale=0.1, vmin=0, vmax=10),
    dict(key="PT_RO_FEED", protocol="modbus", reg=40015, tag_id="PT_RO_FEED",
         desc="RO Membrane Feed Pressure", unit="bar", dtype="uint16", scale=0.1, vmin=0, vmax=25),
    dict(key="PT_RO_CONCENTRATE", protocol="modbus", reg=40016, tag_id="PT_RO_CONCENTRATE",
         desc="RO Concentrate Line Pressure", unit="bar", dtype="uint16", scale=0.1, vmin=0, vmax=25),
    dict(key="ANALYZER_FLUE_O2", protocol="modbus", reg=40017, tag_id="ANALYZER_FLUE_O2",
         desc="Flue Gas Oxygen O2", unit="%", dtype="uint16", scale=0.1, vmin=0, vmax=21),
    dict(key="TT_FLUE_STACK", protocol="modbus", reg=40018, tag_id="TT_FLUE_STACK",
         desc="Flue Gas Temperature", unit="degC", dtype="uint16", scale=0.1, vmin=0, vmax=300),
    dict(key="METER_DOSING_TOTAL", protocol="modbus", reg=40019, tag_id="METER_DOSING_TOTAL",
         desc="Total Chemical Dosed", unit="L", dtype="uint16", scale=1.0, vmin=0, vmax=65535),
    dict(key="SOLAR_AUX_POWER", protocol="modbus", reg=40020, tag_id="SOLAR_AUX_POWER",
         desc="Auxiliary Solar Inverter", unit="kW", dtype="uint16", scale=0.1, vmin=0, vmax=30),

    # ─────────────── MQTT / Sparkplug B (JSON Telemetry Topics) — 20 tags ───────────────
    dict(key="pump101_vibration_rms", protocol="mqtt", tag_id="plant/boiler1/pump101/vibration_rms",
         desc="Pump 1 Vibration RMS", unit="mm/s", dtype="float", vmin=0, vmax=20),
    dict(key="pump101_bearing_temp", protocol="mqtt", tag_id="plant/boiler1/pump101/bearing_temp",
         desc="Pump 1 Bearing Temp", unit="degC", dtype="float", vmin=20, vmax=120),
    dict(key="pump102_vibration_rms", protocol="mqtt", tag_id="plant/boiler1/pump102/vibration_rms",
         desc="Pump 2 Vibration RMS", unit="mm/s", dtype="float", vmin=0, vmax=20),
    dict(key="pump102_bearing_temp", protocol="mqtt", tag_id="plant/boiler1/pump102/bearing_temp",
         desc="Pump 2 Bearing Temp", unit="degC", dtype="float", vmin=20, vmax=120),
    dict(key="ro_pump_vibration_rms", protocol="mqtt", tag_id="plant/watertreatment/ro_pump/vibration_rms",
         desc="RO Pump Vibration RMS", unit="mm/s", dtype="float", vmin=0, vmax=20),
    dict(key="ro_pump_bearing_temp", protocol="mqtt", tag_id="plant/watertreatment/ro_pump/bearing_temp",
         desc="RO Pump Bearing Temp", unit="degC", dtype="float", vmin=20, vmax=120),
    dict(key="boiler_room_temp", protocol="mqtt", tag_id="plant/environment/boiler_room/temp",
         desc="Boiler Room Ambient Temp", unit="degC", dtype="float", vmin=10, vmax=60),
    dict(key="boiler_room_humidity", protocol="mqtt", tag_id="plant/environment/boiler_room/humidity",
         desc="Boiler Room Relative Humidity", unit="%", dtype="float", vmin=0, vmax=100),
    dict(key="water_lab_temp", protocol="mqtt", tag_id="plant/environment/water_lab/temp",
         desc="Water Lab Ambient Temp", unit="degC", dtype="float", vmin=10, vmax=40),
    dict(key="water_lab_humidity", protocol="mqtt", tag_id="plant/environment/water_lab/humidity",
         desc="Water Lab Humidity", unit="%", dtype="float", vmin=0, vmax=100),
    dict(key="chemical_acid_level", protocol="mqtt", tag_id="plant/tanks/chemical_acid/level",
         desc="Sulfuric Acid Level", unit="%", dtype="float", vmin=0, vmax=100),
    dict(key="chemical_caustic_level", protocol="mqtt", tag_id="plant/tanks/chemical_caustic/level",
         desc="Sodium Hydroxide Level", unit="%", dtype="float", vmin=0, vmax=100),
    dict(key="salt_silo_level", protocol="mqtt", tag_id="plant/tanks/salt_silo/level",
         desc="Softener Salt Silo Level", unit="%", dtype="float", vmin=0, vmax=100),
    dict(key="air_compressor_pressure", protocol="mqtt", tag_id="plant/air_compressor/pressure",
         desc="Instrument Air Pressure", unit="bar", dtype="float", vmin=0, vmax=10),
    dict(key="air_compressor_run_hours", protocol="mqtt", tag_id="plant/air_compressor/run_hours",
         desc="Instrument Air Compressor Hours", unit="hrs", dtype="float", vmin=0, vmax=100000),
    dict(key="chiller_temp_in", protocol="mqtt", tag_id="plant/chiller/chilled_water_temp_in",
         desc="Cooling Circuit Temp In", unit="degC", dtype="float", vmin=0, vmax=30),
    dict(key="chiller_temp_out", protocol="mqtt", tag_id="plant/chiller/chilled_water_temp_out",
         desc="Cooling Circuit Temp Out", unit="degC", dtype="float", vmin=0, vmax=30),
    dict(key="chiller_cop", protocol="mqtt", tag_id="plant/chiller/cop",
         desc="Chiller COP Efficiency Ratio", unit="", dtype="float", vmin=0, vmax=10),
    dict(key="stack_co2_ppm", protocol="mqtt", tag_id="plant/stack/co2_emission_ppm",
         desc="Boiler Stack CO2 Emission", unit="ppm", dtype="float", vmin=0, vmax=2000),
    dict(key="stack_dust_opacity", protocol="mqtt", tag_id="plant/stack/dust_opacity",
         desc="Flue Stack Opacity", unit="%", dtype="float", vmin=0, vmax=100),
]

OPCUA_NS = "http://edgegateway.plant/boiler"


def by_protocol(proto):
    return [t for t in TAGS if t["protocol"] == proto]


assert len(TAGS) == 61, f"expected 61 tags, got {len(TAGS)}"
assert len(by_protocol("opcua")) == 21
assert len(by_protocol("modbus")) == 20
assert len(by_protocol("mqtt")) == 20
