# Modbus Register Mapping

## Holding Registers

Addresses are 0-based protocol addresses. Address 0 here is what most PLC manuals call **40001** (holding register) or **00001** (coil); address 6 is 40007. If you read the wrong values with no error, check this offset first.

| Register | Address | Description | Scaling | Type | Example |
|----------|---------|-------------|---------|------|---------|
| HR0 | 0 | Temperature (°C) | ÷ 10 | Signed INT16 | 255 → 25.5°C, 65486 (-50) → -5.0°C |
| HR1 | 1 | Pressure (kPa) | ÷ 10 | Signed INT16 | 1013 → 101.3 kPa |
| HR2 | 2 | Speed (RPM) | Direct | Unsigned UINT16 | 1500 → 1500 RPM |
| HR3 | 3 | Flow rate (L/min) | ÷ 10 | Unsigned UINT16 | 100 → 10.0 L/min |
| HR4 | 4 | Temperature setpoint (°C) | ÷ 10 | Signed INT16 | Written by recipe (-3276.8 ~ 3276.7) |
| HR5 | 5 | Speed setpoint (RPM) | Direct | Unsigned UINT16 | Written by recipe (0 ~ 65535) |
| HR6 | 6 | Pressure limit (kPa) | ÷ 10 | Signed INT16 | Written by recipe (-3276.8 ~ 3276.7) |

Signed registers are the PLC's `INT` (two's complement): the wire value 65486 means -50, so the HMI shows -5.0°C, not 6548.6°C. Recipe values outside the range of the register are rejected before anything is written.

## Coils

| Coil | Address | Description | Notes |
|------|---------|-------------|-------|
| Coil0 | 0 | Running | Always true during simulation |
| Coil1 | 1 | Alarm active | Simulator mode: written by AlarmEngine (through the master) to the built-in slave, only when the alarm state changes. Real-PLC mode (`useBuiltInSimulator: false`): the HMI writes no coil unless `connection.alarmCoilAddress` is set; then it writes that coil on change and once after each connect |
| Coil2 | 2 | Emergency stop | false during simulation |
| Coil3 | 3 | Heating | Temperature < Setpoint |

## Connection Parameters

- Protocol: Modbus TCP
- Default IP: 127.0.0.1 (must stay 127.0.0.1 in simulator mode: the built-in slave listens on loopback only)
- Default Port: 502
- Slave ID (Unit ID): 1 — set `connection.slaveId` in `config.json` if your device or gateway uses another one
- Poll interval: 500 ms (configurable: 100/500/1000/2000)
