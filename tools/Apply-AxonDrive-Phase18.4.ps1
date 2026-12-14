[CmdletBinding()]
param([string]$PatchPath = "$HOME\Downloads\AxonDrive-Phase18.4-Edge-Intelligence.patch")
$ErrorActionPreference = 'Stop'
$repo = Join-Path $HOME 'Downloads\AxonDrive'
Set-Location $repo
if (-not (Test-Path '.git')) { throw "AxonDrive Git repository not found: $repo" }
$project = '.\edge\AxonDrive.EdgeService\AxonDrive.EdgeService.csproj'
if (Test-Path $project) { throw 'Phase 18.4 project already exists. Do not apply the patch again.' }
if (-not (Test-Path $PatchPath)) { throw "Phase 18.4 patch not found: $PatchPath" }
Write-Host 'Checking Phase 18.4 patch compatibility...' -ForegroundColor Cyan
git apply --check $PatchPath
if ($LASTEXITCODE -ne 0) { throw 'Patch compatibility check failed. No changes were applied.' }
git apply $PatchPath
if ($LASTEXITCODE -ne 0) { throw 'Patch application failed. Inspect git status; do not force-apply.' }
dotnet sln AxonDrive.slnx add edge/AxonDrive.EdgeService/AxonDrive.EdgeService.csproj
if ($LASTEXITCODE -ne 0) { throw 'Could not add AxonDrive.EdgeService to AxonDrive.slnx.' }
Write-Host 'Phase 18.4 source installed and solution updated.' -ForegroundColor Green
Write-Host 'Next: dotnet restore edge/AxonDrive.EdgeService; dotnet build AxonDrive.slnx; npm run build.' -ForegroundColor Cyan
