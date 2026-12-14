# AxonDrive Edge Gateway (Bluetooth ELM327 / Windows)

This first edge release targets Windows Bluetooth Classic adapters that expose a Serial Port Profile (SPP) virtual COM port. It uses the existing AxonDrive device gateway routes:

- `POST /api/device-gateway/{deviceId}/pair`
- `POST /api/device-gateway/{deviceId}/heartbeat`
- `POST /api/device-gateway/{deviceId}/telemetry`

The gateway is read-only. It does not send Mode 04 (clear DTC), actuator, coding, or ECU write commands.

## Build

From the AxonDrive repository root:

```powershell
dotnet sln AxonDrive.slnx add edge/AxonDrive.EdgeGateway/AxonDrive.EdgeGateway.csproj
dotnet restore edge/AxonDrive.EdgeGateway/AxonDrive.EdgeGateway.csproj
dotnet build edge/AxonDrive.EdgeGateway/AxonDrive.EdgeGateway.csproj
```

## Before a physical adapter is purchased

```powershell
dotnet run --project edge/AxonDrive.EdgeGateway -- --self-test
```

The self-test uses a software ELM327 response simulator. It never connects to a vehicle and never uploads synthetic data as physical telemetry.

## Discover Bluetooth COM ports

Pair the adapter in Windows Settings first, then:

```powershell
dotnet run --project edge/AxonDrive.EdgeGateway -- --list-ports
```

Windows Bluetooth SPP devices generally expose an outgoing COM port. Use the outgoing port shown in Device Manager or Bluetooth COM Ports settings.

## Provision and pair an OBD gateway

1. Start the AxonDrive API in Development on `http://127.0.0.1:5080`.
2. In AxonDrive Connectivity, provision a device with type `ObdGateway` for an eligible vehicle.
3. Copy the one-time device ID and pairing code.
4. Pair the gateway. The code is read without echo and the returned device token is protected using Windows DPAPI for the current Windows user.

```powershell
dotnet run --project edge/AxonDrive.EdgeGateway -- --pair --device-id YOUR-DEVICE-GUID --api http://127.0.0.1:5080
```

## Connect to the adapter

```powershell
dotnet run --project edge/AxonDrive.EdgeGateway -- --port COM7 --baud 38400 --device-id YOUR-DEVICE-GUID --api http://127.0.0.1:5080
```

If the adapter does not respond, try the baud rate specified by its seller/manufacturer (common serial settings vary by adapter). Do not assume every product advertised as ELM327 V2.1 implements the full command set.

## Data and limitations

- Discovers supported PID blocks before requesting live values.
- Reads supported engine load, coolant temperature, RPM, speed, intake temperature, MAF, throttle and control-module voltage.
- Reads confirmed (Mode 03) and pending (Mode 07) DTCs. When both scans return valid positive responses, sends a complete scan with the same telemetry sequence so the existing Diagnostics module can persist it.
- Sends only the existing AxonDrive telemetry fields: speed, RPM, coolant and control-module voltage.
- Stores the device token encrypted with Windows DPAPI under the current Windows user profile.
- Stores sequence state and a bounded 5,000-sample JSONL offline queue under `%LOCALAPPDATA%\AxonDrive\EdgeGateway`.
- Reconciles uncertain HTTP retries against the authenticated heartbeat sequence before replaying a sample.
- Uses UTC timestamps in the gateway output. The server records its own receive timestamp.
- Physical readings are only as reliable as the adapter, ECU, vehicle protocol and PID implementation.
- DTC scans are attached to telemetry only when both Mode 03 and Mode 07 return valid responses. A timeout or `NO DATA` is not treated as an empty/all-clear scan.
- The simulator is local-only. It cannot be paired to an `ObdGateway` device and cannot upload synthetic readings.

For a remote API host, use HTTPS. The current development backend intentionally accepts plain HTTP only from loopback clients.

## Phase 18.2 — local hardware inventory and adapter probe

The browser cannot enumerate the Windows computer's Bluetooth devices or serial ports. Run local discovery on the Windows machine that hosts the Edge Gateway:

```powershell
& ".\tools\Get-AxonHardware.ps1"
& ".\tools\Get-AxonHardware.ps1" -Json
```

The inventory reports present Windows Bluetooth PnP devices and serial ports. This is an operating-system inventory only; it does not authenticate or identify an ELM327 adapter.

List ports visible to the .NET gateway:

```powershell
dotnet run --project edge/AxonDrive.EdgeGateway -- --list-ports
```

Probe one candidate COM port without issuing vehicle diagnostic or control commands:

```powershell
dotnet run --project edge/AxonDrive.EdgeGateway -- --probe-port COM7 --baud 38400
```

The probe sends adapter setup/identity commands `ATZ` and `ATI` only. It does not issue OBD-II Mode 01/03/04 requests. A positive identity string is not proof that an inexpensive clone is genuine or fully protocol-compatible. Probe outcomes are appended to `%LOCALAPPDATA%\\AxonDrive\\EdgeGateway\\hardware-events.jsonl`.

The Hardware tab in AxonDrive Web displays registered OBD gateway records from the existing connectivity API. It intentionally does not claim to display local Bluetooth discovery results; those remain local to the Windows Edge Gateway tools.

## Phase 18.3 — live connection intelligence

The gateway now reconnects after serial/adapter failures with bounded exponential backoff (2, 4, 8, 16, then 30 seconds). It measures each PID read-cycle duration, counts timeouts and failures, records authenticated API acceptance, and maintains a bounded in-memory event view plus a rotating local JSONL event log.

A read-only local health API binds only to `127.0.0.1` (default port 5183):

```text
GET http://127.0.0.1:5183/health
GET http://127.0.0.1:5183/events
```

The API exposes connection state, COM port, adapter identity string, identity-pin state, last/average read latency, timeout/failure/reconnect counts, last successful read, last accepted API heartbeat/telemetry and recent events. It does not expose the device token, pairing code, VIN, GPS or driver data. CORS is restricted to the local Vite origins `http://127.0.0.1:5173` and `http://localhost:5173`; the service is loopback-only and read-only.

Run a monitor self-test without a device ID or hardware:

```powershell
dotnet run --project edge/AxonDrive.EdgeGateway -- --health-self-test
```

Optional adapter identity pinning (first connection):

```powershell
dotnet run --project edge/AxonDrive.EdgeGateway -- --port COM7 --baud 38400 --device-id YOUR-DEVICE-GUID --api http://127.0.0.1:5080 --trust-adapter
```

The identity pin is a DPAPI-protected hash of the adapter's reported `ATZ` identity string, scoped to the AxonDrive device ID and current Windows user. It can detect a changed identity string, but it is **not cryptographic adapter authentication**; inexpensive ELM327 clones can report identical or spoofed strings. A mismatch blocks telemetry until the adapter is reviewed. Only after intentional replacement, use `--replace-adapter-pin` to replace the local pin.

The local health listener defaults to port 5183. Override it with `--status-port 5184` if the port is already in use, and set `VITE_AXON_EDGE_HEALTH_URL=http://127.0.0.1:5184/health` in the web app's `.env.local` to match. The Hardware page polls the local health API every two seconds while the gateway is running. If the local service is not reachable, the page continues to show server registry status separately.

The server's existing authenticated heartbeat/telemetry endpoints remain the only cloud health signal in this phase. Detailed Bluetooth and serial health stays local to the Edge Gateway; it is not falsely represented as server-persisted hardware telemetry.
