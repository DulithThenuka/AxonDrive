[CmdletBinding()]
param(
    [switch]$Json
)

$ErrorActionPreference = 'Stop'

$serialPorts = @()
try {
    $serialPorts = @(Get-CimInstance Win32_SerialPort -ErrorAction Stop | ForEach-Object {
        [pscustomobject]@{
            port = [string]$_.DeviceID
            name = [string]$_.Name
            pnpDeviceId = [string]$_.PNPDeviceID
            status = [string]$_.Status
        }
    })
} catch {
    Write-Warning "Unable to enumerate Win32 serial ports: $($_.Exception.Message)"
}

$bluetoothDevices = @()
try {
    $bluetoothDevices = @(Get-PnpDevice -Class Bluetooth -PresentOnly -ErrorAction Stop | ForEach-Object {
        [pscustomobject]@{
            name = [string]$_.FriendlyName
            status = [string]$_.Status
            instanceId = [string]$_.InstanceId
        }
    })
} catch {
    Write-Warning "Bluetooth PnP enumeration unavailable: $($_.Exception.Message)"
}

$report = [pscustomobject]@{
    scannedAtUtc = (Get-Date).ToUniversalTime().ToString('o')
    computer = $env:COMPUTERNAME
    serialPorts = $serialPorts
    bluetoothDevices = $bluetoothDevices
    notes = @(
        'This inventory reports Windows-present devices; it does not prove an adapter is an ELM327.',
        'Bluetooth Classic SPP adapters commonly expose an outgoing virtual COM port after pairing.',
        'A COM port must be probed before it is treated as a responsive diagnostic adapter.',
        'The browser cannot enumerate local Bluetooth devices or COM ports directly.'
    )
}

if ($Json) {
    $report | ConvertTo-Json -Depth 6
    return
}

Write-Host "`n=== AXONDRIVE HARDWARE INVENTORY ===" -ForegroundColor Cyan
Write-Host "Scanned: $($report.scannedAtUtc)"
Write-Host "`n=== SERIAL / COM PORTS ===" -ForegroundColor Cyan
if ($serialPorts.Count) { $serialPorts | Format-Table port, name, status -AutoSize }
else { Write-Host 'No present serial ports detected.' -ForegroundColor Yellow }
Write-Host "`n=== PRESENT BLUETOOTH DEVICES ===" -ForegroundColor Cyan
if ($bluetoothDevices.Count) { $bluetoothDevices | Format-Table name, status -AutoSize }
else { Write-Host 'No present Bluetooth devices detected, or PnP enumeration is unavailable.' -ForegroundColor Yellow }
Write-Host "`nInventory only. Adapter identity is not verified until a serial probe succeeds." -ForegroundColor DarkGray
