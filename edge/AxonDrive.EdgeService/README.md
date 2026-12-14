# AxonDrive Edge Intelligence (Phase 18.4)

A Windows Service supervisor for one or more existing AxonDrive Edge Gateway agents. The service does not implement a second OBD-II stack: it launches the tested `AxonDrive.EdgeGateway.exe` once per configured device, assigns a unique local health port, monitors the child process, and restarts a crashed child with bounded backoff.

## Architecture and security boundaries

- Windows Service name: `AxonDriveEdgeService`.
- Local read-only supervisor API: `http://127.0.0.1:5190/health`, `/devices`, `/events`.
- Each gateway agent retains its own loopback health API (default 5183, then unique ports per configured device).
- Configuration is DPAPI CurrentUser encrypted under `%ProgramData%\AxonDrive\EdgeService`.
- Device tokens and adapter identity pins remain in the existing Edge Gateway DPAPI store under `%LOCALAPPDATA%\AxonDrive\EdgeGateway`.
- **The Windows Service must run as the same Windows account that paired the gateway device tokens.** Do not change it to LocalSystem/LocalService without explicitly migrating/re-pairing credentials.
- The local supervisor API binds only to loopback and is read-only. It never returns pairing codes, device tokens, VINs, GPS or driver information.
- Multiple configured devices must have unique device IDs, COM ports and local status ports. A physical Bluetooth adapter and its driver must support the requested simultaneous connections.
- The service supervises child processes. A gateway that loses Bluetooth remains alive and uses Phase 18.3's internal reconnect policy; the service restarts it if the process exits.

## Configure and validate

Run under the Windows account that will own the service:

```powershell
& "$env:ProgramFiles\AxonDrive\Edge\EdgeService\AxonDrive.EdgeService.exe" --configure
& "$env:ProgramFiles\AxonDrive\Edge\EdgeService\AxonDrive.EdgeService.exe" --validate-config
```

Before enabling a device, provision it as an `ObdGateway` in AxonDrive and pair it interactively using the existing Edge Gateway `--pair` command under the same Windows account. The service configuration stores only device ID, display name, COM port, baud rate, polling interval and local status port; it never stores the pairing code or device token.

## Install / maintenance

Run `tools/Install-AxonEdgeService.ps1` from an elevated PowerShell window. It publishes both projects, installs the Windows Service as the current Windows account, prompts for that account's password without writing it to disk, sets automatic startup and service recovery actions, and restricts the ProgramData configuration folder to that account and SYSTEM.

Use `tools/Configure-AxonEdgeService.ps1` to edit the encrypted configuration. Use `tools/Remove-AxonEdgeService.ps1` to remove the service while preserving configuration, tokens and logs.

## Health API

```text
GET http://127.0.0.1:5190/health
GET http://127.0.0.1:5190/devices
GET http://127.0.0.1:5190/events
```

Only GET and OPTIONS are supported. CORS is limited to the local Vite development origins `http://127.0.0.1:5173` and `http://localhost:5173`.

## Signed update flow

1. Generate the update key once: `AxonDrive.EdgeService.exe --generate-update-key`. The private key is DPAPI-protected for the current user and stays outside the repository; the public key is stored in ProgramData.
2. Publish a package: `tools/Publish-AxonEdgeUpdate.ps1 -Version 1.0.1`.
3. The script creates a ZIP with `EdgeGateway/` and `EdgeService/`, writes a manifest containing its SHA-256 hash and signs the exact manifest bytes with RSA-PSS/SHA-256.
4. Apply only a signed package: `tools/Apply-AxonEdgeUpdate.ps1 -ManifestPath ... -SignaturePath ... -PackagePath ...`. The installed verifier validates the signature, hash, package layout and archive paths before stopping the service. The script backs up current binaries and restores them if the updated service fails its health check.

The private signing key must never be committed or distributed. The public key is the trust anchor; rotating it requires a separately reviewed key-rotation procedure. Updates are operator-initiated in this phase, not downloaded or installed automatically.

## Tests

```powershell
dotnet run --project edge/AxonDrive.EdgeService -- --self-test
dotnet build AxonDrive.slnx
cd apps/web
npm run build
```

The self-test validates configuration constraints, duplicate COM-port rejection, RSA-PSS signing and the multi-device runtime registry. Hardware integration still requires a compatible physical adapter and vehicle.
