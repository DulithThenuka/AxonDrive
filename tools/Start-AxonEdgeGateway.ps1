param(
    [switch]$SelfTest,
    [switch]$ListPorts,
    [switch]$Pair,
    [string]$DeviceId,
    [string]$Port,
    [string]$Api = "http://127.0.0.1:5080",
    [int]$Baud = 38400,
    [int]$IntervalMs = 2000
)
$ErrorActionPreference = 'Stop'
$project = Join-Path $PSScriptRoot '..\edge\AxonDrive.EdgeGateway\AxonDrive.EdgeGateway.csproj'
if (!(Test-Path $project)) { throw "Edge Gateway project not found: $project" }
if ($SelfTest) { dotnet run --project $project -- --self-test; exit $LASTEXITCODE }
if ($ListPorts) { dotnet run --project $project -- --list-ports; exit $LASTEXITCODE }
if ([string]::IsNullOrWhiteSpace($DeviceId)) { throw "Supply -DeviceId with the AxonDrive OBD Gateway device ID." }
if ($Pair) {
    dotnet run --project $project -- --pair --device-id $DeviceId --api $Api
    exit $LASTEXITCODE
}
if ([string]::IsNullOrWhiteSpace($Port)) { throw "Supply -Port COMx. Run with -ListPorts to discover ports." }
dotnet run --project $project -- --port $Port --baud $Baud --interval-ms $IntervalMs --device-id $DeviceId --api $Api
exit $LASTEXITCODE
