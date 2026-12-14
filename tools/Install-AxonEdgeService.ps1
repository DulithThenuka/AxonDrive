[CmdletBinding()]
param(
    [string]$InstallRoot = "$env:ProgramFiles\AxonDrive\Edge"
)
$ErrorActionPreference = 'Stop'
$serviceName = 'AxonDriveEdgeService'
$repo = Split-Path -Parent $PSScriptRoot

$principal = New-Object Security.Principal.WindowsPrincipal([Security.Principal.WindowsIdentity]::GetCurrent())
if (-not $principal.IsInRole([Security.Principal.WindowsBuiltInRole]::Administrator)) {
    throw 'Run this installer from an elevated PowerShell window (Run as Administrator).'
}
if (Get-Service -Name $serviceName -ErrorAction SilentlyContinue) {
    throw "Service $serviceName already exists. Use the service maintenance procedure; this installer will not overwrite it."
}

$publishRoot = Join-Path $env:TEMP 'AxonDrive-EdgeService-Publish'
$gatewayOut = Join-Path $publishRoot 'EdgeGateway'
$serviceOut = Join-Path $publishRoot 'EdgeService'
New-Item -ItemType Directory -Force -Path $gatewayOut,$serviceOut | Out-Null

Push-Location $repo
try {
    dotnet publish '.\edge\AxonDrive.EdgeGateway\AxonDrive.EdgeGateway.csproj' -c Release -r win-x64 --self-contained false -o $gatewayOut
    if ($LASTEXITCODE -ne 0) { throw 'Edge Gateway publish failed.' }
    dotnet publish '.\edge\AxonDrive.EdgeService\AxonDrive.EdgeService.csproj' -c Release -r win-x64 --self-contained false -o $serviceOut
    if ($LASTEXITCODE -ne 0) { throw 'Edge Service publish failed.' }
} finally { Pop-Location }

$gatewayInstall = Join-Path $InstallRoot 'EdgeGateway'
$serviceInstall = Join-Path $InstallRoot 'EdgeService'
New-Item -ItemType Directory -Force -Path $InstallRoot,$gatewayInstall,$serviceInstall | Out-Null
Copy-Item (Join-Path $gatewayOut '*') $gatewayInstall -Recurse -Force
Copy-Item (Join-Path $serviceOut '*') $serviceInstall -Recurse -Force

$dataRoot = Join-Path $env:ProgramData 'AxonDrive\EdgeService'
New-Item -ItemType Directory -Force -Path $dataRoot | Out-Null
$currentAccount = [Security.Principal.WindowsIdentity]::GetCurrent().Name
$acl = Get-Acl $dataRoot
$userRule = New-Object Security.AccessControl.FileSystemAccessRule($currentAccount,'Modify','ContainerInherit,ObjectInherit','None','Allow')
$systemRule = New-Object Security.AccessControl.FileSystemAccessRule('NT AUTHORITY\SYSTEM','FullControl','ContainerInherit,ObjectInherit','None','Allow')
$acl.SetAccessRule($userRule)
$acl.SetAccessRule($systemRule)
Set-Acl -Path $dataRoot -AclObject $acl

$serviceExe = Join-Path $serviceInstall 'AxonDrive.EdgeService.exe'
if (-not (Test-Path $serviceExe)) { throw "Published service executable missing: $serviceExe" }
$publicKey = Join-Path $dataRoot 'update-public-key.pem'
if (-not (Test-Path $publicKey)) {
    & $serviceExe --generate-update-key
    if ($LASTEXITCODE -ne 0) { throw 'Could not create the update signing key.' }
}
& $serviceExe --configure
if ($LASTEXITCODE -ne 0) { throw 'Edge Service configuration failed.' }

Write-Host "The Windows service will run as $currentAccount so existing current-user DPAPI pairing tokens remain accessible." -ForegroundColor Cyan
$securePassword = Read-Host "Enter the Windows account password for $currentAccount" -AsSecureString
$credential = [PSCredential]::new($currentAccount, $securePassword)
$binaryPath = '"' + $serviceExe + '"'
New-Service -Name $serviceName -DisplayName 'AxonDrive Edge Intelligence' -Description 'Supervises AxonDrive OBD-II vehicle gateway agents.' -BinaryPathName $binaryPath -Credential $credential -StartupType Automatic | Out-Null
& sc.exe failure $serviceName reset= 86400 actions= restart/5000/restart/15000/restart/30000 | Out-Null
& sc.exe failureflag $serviceName 1 | Out-Null
try {
    Start-Service -Name $serviceName
    (Get-Service -Name $serviceName).WaitForStatus('Running',[TimeSpan]::FromSeconds(30))
} catch {
    Write-Warning 'Service did not start. Check that this Windows account has the Log on as a service right and that its password is correct.'
    throw
}
Write-Host "AxonDrive Edge Intelligence installed and running as $serviceName." -ForegroundColor Green
Write-Host "Local read-only service API: http://127.0.0.1:5190/health" -ForegroundColor Cyan
Write-Host 'The service must run under the same Windows account used to pair the gateway tokens (DPAPI CurrentUser).' -ForegroundColor Yellow
