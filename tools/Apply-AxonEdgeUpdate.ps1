[CmdletBinding()]
param(
    [Parameter(Mandatory=$true)][string]$ManifestPath,
    [Parameter(Mandatory=$true)][string]$SignaturePath,
    [Parameter(Mandatory=$true)][string]$PackagePath,
    [string]$InstallRoot = "$env:ProgramFiles\AxonDrive\Edge"
)
$ErrorActionPreference = 'Stop'
$serviceName = 'AxonDriveEdgeService'
$principal = New-Object Security.Principal.WindowsPrincipal([Security.Principal.WindowsIdentity]::GetCurrent())
if (-not $principal.IsInRole([Security.Principal.WindowsBuiltInRole]::Administrator)) { throw 'Run update from an elevated PowerShell window.' }
$serviceExe = Join-Path $InstallRoot 'EdgeService\AxonDrive.EdgeService.exe'
if (-not (Test-Path $serviceExe)) { throw 'Installed Edge Service verifier was not found.' }
$stage = Join-Path $env:TEMP ('AxonEdgeUpdate-' + [guid]::NewGuid().ToString('N'))
$backup = Join-Path (Join-Path $env:ProgramData 'AxonDrive\EdgeService\update-backups') (Get-Date -Format 'yyyyMMdd-HHmmss')
New-Item -ItemType Directory -Force -Path $stage,$backup | Out-Null
$verifiedPackage = Join-Path $stage (Split-Path -Leaf $PackagePath)
Copy-Item -LiteralPath $PackagePath -Destination $verifiedPackage
& $serviceExe --verify-update $ManifestPath $SignaturePath $verifiedPackage
if ($LASTEXITCODE -ne 0) { throw 'Signed update verification failed. Service was not stopped and no installed files were changed.' }
Expand-Archive -LiteralPath $verifiedPackage -DestinationPath $stage -Force
foreach ($folder in @('EdgeGateway','EdgeService')) {
    if (-not (Test-Path (Join-Path $stage $folder))) { throw "Update archive is missing $folder." }
}
$service = Get-Service -Name $serviceName -ErrorAction Stop
$wasRunning = $service.Status -eq 'Running'
if ($wasRunning) { Stop-Service -Name $serviceName -Force; $service.WaitForStatus('Stopped',[TimeSpan]::FromSeconds(30)) }
try {
    foreach ($folder in @('EdgeGateway','EdgeService')) {
        $current = Join-Path $InstallRoot $folder
        if (Test-Path $current) { Move-Item -LiteralPath $current -Destination (Join-Path $backup $folder) }
        Move-Item -LiteralPath (Join-Path $stage $folder) -Destination $current
    }
    if ($wasRunning) {
        Start-Service -Name $serviceName
        (Get-Service -Name $serviceName).WaitForStatus('Running',[TimeSpan]::FromSeconds(30))
        $healthy = $false
        for ($i=0; $i -lt 15; $i++) {
            try { $null = Invoke-RestMethod -Uri 'http://127.0.0.1:5190/health' -TimeoutSec 2; $healthy = $true; break } catch { Start-Sleep -Seconds 2 }
        }
        if (-not $healthy) { throw 'Service started but local health endpoint did not become available.' }
    }
    Write-Host "Signed AxonDrive Edge update applied. Backup: $backup" -ForegroundColor Green
} catch {
    try { if ((Get-Service $serviceName).Status -ne 'Stopped') { Stop-Service $serviceName -Force } } catch { }
    foreach ($folder in @('EdgeGateway','EdgeService')) {
        $current = Join-Path $InstallRoot $folder
        $old = Join-Path $backup $folder
        if (Test-Path $old) {
            if (Test-Path $current) { Remove-Item -LiteralPath $current -Recurse -Force }
            Move-Item -LiteralPath $old -Destination $current
        }
    }
    if ($wasRunning) { Start-Service -Name $serviceName }
    throw "Update failed and previous binaries were restored: $($_.Exception.Message)"
} finally {
    if (Test-Path $stage) { Remove-Item -LiteralPath $stage -Recurse -Force -ErrorAction SilentlyContinue }
}
