[CmdletBinding()]
param(
    [Parameter(Mandatory=$true)][ValidatePattern('^\d+\.\d+\.\d+(\.\d+)?$')][string]$Version,
    [string]$InstallRoot = "$env:ProgramFiles\AxonDrive\Edge"
)
$ErrorActionPreference = 'Stop'
$repo = Split-Path -Parent $PSScriptRoot
$release = Join-Path $repo "artifacts\AxonEdgeUpdate\$Version"
$stage = Join-Path $release 'stage'
if (Test-Path $stage) { Remove-Item -LiteralPath $stage -Recurse -Force }
$gatewayOut = Join-Path $stage 'EdgeGateway'
$serviceOut = Join-Path $stage 'EdgeService'
New-Item -ItemType Directory -Force -Path $gatewayOut,$serviceOut | Out-Null
Push-Location $repo
try {
    dotnet publish '.\edge\AxonDrive.EdgeGateway\AxonDrive.EdgeGateway.csproj' -c Release -r win-x64 --self-contained false -o $gatewayOut
    if ($LASTEXITCODE -ne 0) { throw 'Edge Gateway publish failed.' }
    dotnet publish '.\edge\AxonDrive.EdgeService\AxonDrive.EdgeService.csproj' -c Release -r win-x64 --self-contained false -o $serviceOut
    if ($LASTEXITCODE -ne 0) { throw 'Edge Service publish failed.' }
} finally { Pop-Location }
$packageName = "AxonDrive-Edge-$Version-win-x64.zip"
$package = Join-Path $release $packageName
if (Test-Path $package) { Remove-Item $package -Force }
Add-Type -AssemblyName System.IO.Compression
Add-Type -AssemblyName System.IO.Compression.FileSystem
$archive = [System.IO.Compression.ZipFile]::Open($package, [System.IO.Compression.ZipArchiveMode]::Create)
try {
    foreach ($item in @(@{ Name='EdgeGateway'; Path=$gatewayOut }, @{ Name='EdgeService'; Path=$serviceOut })) {
        Get-ChildItem -LiteralPath $item.Path -File -Recurse | ForEach-Object {
            $relative = $_.FullName.Substring($item.Path.Length).TrimStart('\','/') -replace '\\','/'
            $entryName = "$($item.Name)/$relative"
            [System.IO.Compression.ZipFileExtensions]::CreateEntryFromFile($archive, $_.FullName, $entryName, [System.IO.Compression.CompressionLevel]::Optimal) | Out-Null
        }
    }
} finally { $archive.Dispose() }
$hash = (Get-FileHash -Path $package -Algorithm SHA256).Hash
$manifest = [ordered]@{ version=$Version; packageFileName=$packageName; packageSha256=$hash; minimumServiceVersion='1.0.0'; releaseNotes='AxonDrive Edge Intelligence signed update.' }
$manifestPath = Join-Path $release 'manifest.json'
$manifestJson = $manifest | ConvertTo-Json -Depth 5
[System.IO.File]::WriteAllText($manifestPath, $manifestJson, [System.Text.UTF8Encoding]::new($false))
$serviceExe = Join-Path $InstallRoot 'EdgeService\AxonDrive.EdgeService.exe'
if (-not (Test-Path $serviceExe)) { throw 'Installed Edge Service is required to sign update manifests.' }
& $serviceExe --sign-update-manifest $manifestPath
if ($LASTEXITCODE -ne 0) { throw 'Manifest signing failed.' }
Write-Host "Signed update package created: $release" -ForegroundColor Green
Write-Host "Package: $packageName"
Write-Host "SHA-256: $hash"
