[CmdletBinding()]
param()
$ErrorActionPreference = 'Stop'
$serviceName = 'AxonDriveEdgeService'
$service = Get-Service -Name $serviceName -ErrorAction SilentlyContinue
if (-not $service) { Write-Host 'AxonDrive Edge Service is not installed.'; return }
if ($service.Status -ne 'Stopped') { Stop-Service -Name $serviceName -Force; $service.WaitForStatus('Stopped',[TimeSpan]::FromSeconds(30)) }
& sc.exe delete $serviceName | Out-Null
Write-Host 'Service removed. ProgramData configuration, DPAPI tokens and logs were intentionally preserved.' -ForegroundColor Green
