[CmdletBinding()]
param([string]$InstallRoot = "$env:ProgramFiles\AxonDrive\Edge")
$ErrorActionPreference = 'Stop'
$serviceName = 'AxonDriveEdgeService'
$serviceExe = Join-Path $InstallRoot 'EdgeService\AxonDrive.EdgeService.exe'
if (-not (Test-Path $serviceExe)) { throw "AxonDrive Edge Service not found: $serviceExe" }
$service = Get-Service -Name $serviceName -ErrorAction SilentlyContinue
if ($service -and $service.Status -eq 'Running') { Stop-Service -Name $serviceName; $service.WaitForStatus('Stopped',[TimeSpan]::FromSeconds(20)) }
& $serviceExe --configure
if ($LASTEXITCODE -ne 0) { throw 'Configuration was not saved.' }
if ($service) { Start-Service -Name $serviceName; (Get-Service -Name $serviceName).WaitForStatus('Running',[TimeSpan]::FromSeconds(30)) }
Write-Host 'Configuration saved. Service restarted.' -ForegroundColor Green
