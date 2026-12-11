# Development-only simulator. No vehicle hardware, vehicle commands or real sensor data.
# Run against the loopback backend. Credentials are held in process memory only.
param([switch]$IncidentDemo, [switch]$DiagnosticDemo)
$ErrorActionPreference = 'Stop'
$interval = if ($IncidentDemo -or $DiagnosticDemo) { 2 } else { 10 }
$base = 'http://127.0.0.1:5080/api/device-gateway'
$id = [Guid]::Parse((Read-Host 'Enter device ID').Trim())
$secure = Read-Host 'Enter one-time pairing code' -AsSecureString
$ptr = [Runtime.InteropServices.Marshal]::SecureStringToBSTR($secure)
try {
    $code = [Runtime.InteropServices.Marshal]::PtrToStringBSTR($ptr).Trim()
    if ($code -notmatch '^[0-9a-fA-F]{64}$') { throw 'Invalid pairing code format.' }
    $body = @{ code = $code } | ConvertTo-Json -Compress
    try { $pair = Invoke-RestMethod -Uri "$base/$id/pair" -Method Post -ContentType 'application/json' -Body $body -MaximumRedirection 0 -TimeoutSec 15 }
    catch { throw 'Pairing failed. Verify the local API, device ID and unused code. If the result is uncertain, revoke the device and provision again.' }
} finally {
    [Runtime.InteropServices.Marshal]::ZeroFreeBSTR($ptr)
    $secure.Dispose()
    $code = $null
    $body = $null
}
if ($pair.kind -ne 'Simulator' -or !$pair.deviceToken) { throw 'Use a Simulator device only. Revoke the paired device if the wrong kind was selected.' }
$headers = @{ Authorization = "Bearer $($pair.deviceToken)" }
$pair = $null
Write-Host "Simulator paired. Sending synthetic readings every $interval seconds. Ctrl+C stops it." -ForegroundColor Green
$seq = 1
try {
    while ($true) {
        # Fictional closed loop near 0 latitude, 0 longitude; never real vehicle coordinates.
        $angle = $seq * (0.0025 * $interval)
        $latitude = 0.01 * [Math]::Sin($angle)
        $longitude = 0.01 * [Math]::Cos($angle)
        $speed = 10
        $rpm = 800 + $speed * 22
        $coolant = (Get-Random -Minimum 780 -Maximum 981) / 10.0
        $volts = (Get-Random -Minimum 132 -Maximum 145) / 10.0
        if ($IncidentDemo -or $DiagnosticDemo) {
            # Repeat a synthetic test pattern; never use this as a physical driving scenario.
            $step = ($seq - 1) % 8
            $speed = @(20, 60, 20, 20, 20, 20, 20, 20)[$step]
            $rpm = if ($step -eq 5) { 6800 } else { 800 + $speed * 22 }
            $coolant = if ($step -eq 3) { 115 } else { 90 }
            $volts = if ($step -eq 4) { 11.0 } else { 13.8 }
        }
        $sample = @{
            sequence = $seq
            latitude = [Math]::Round($latitude, 7)
            longitude = [Math]::Round($longitude, 7)
            speedKph = $speed
            engineRpm = $rpm
            coolantCelsius = $coolant
            batteryVolts = $volts
        }
        if ($DiagnosticDemo) {
            # Explicit complete synthetic scan, only on selected samples. Omission is not a clear.
            $scanStep = ($seq - 1) % 8
            if ($scanStep -in @(0, 2, 4, 7)) {
                $confirmed = @(); $pending = @()
                if ($scanStep -eq 0) { $pending = @('P0118') }
                if ($scanStep -eq 2) { $confirmed = @('P0118'); $pending = @('P0300') }
                if ($scanStep -eq 4) { $confirmed = @('P0562') }
                $sample.diagnostics = @{ complete = $true; confirmed = $confirmed; pending = $pending }
            }
        }
        $sample = $sample | ConvertTo-Json -Depth 5 -Compress
        try {
            $null = Invoke-RestMethod -Uri "$base/$id/heartbeat" -Method Post -Headers $headers -MaximumRedirection 0 -TimeoutSec 15
            $null = Invoke-RestMethod -Uri "$base/$id/telemetry" -Method Post -Headers $headers -ContentType 'application/json' -Body $sample -MaximumRedirection 0 -TimeoutSec 15
        } catch { throw 'Gateway request failed. The simulator has stopped. Refresh Connectivity; revoke and provision again to restart with a new credential.' }
        Write-Host "$(Get-Date -Format HH:mm:ss) | synthetic sample $seq accepted | $speed km/h"
        $seq++
        Start-Sleep -Seconds $interval
    }
} finally {
    $headers.Clear()
    Write-Host 'Simulator stopped. Revoke its device credential in Connectivity before starting a new session.'
}
