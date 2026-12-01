# Builds a portable, self-contained zip (no .NET install needed on the target PC).
#   powershell -File .\package.ps1 [-Arch x64|arm64] [-Version 1.2.3]
# Output: artifacts\MoonlightTailscaleEnterprise-<arch>.zip (+ .sha256)
#
# Native runtime libraries ship as normal files next to the exe instead of being unpacked into
# %TEMP% at runtime, so nothing runs from a user-writable temp folder.
param(
    [ValidateSet('x64', 'arm64')][string]$Arch = 'x64',
    [string]$Version = '1.0.0'
)
$ErrorActionPreference = 'Stop'

. (Join-Path $PSScriptRoot 'tools\find-dotnet.ps1')
$dotnet = Find-DotnetSdk

$proj = Join-Path $PSScriptRoot 'src\MoonlightTailscaleEnterprise\MoonlightTailscaleEnterprise.csproj'
$artifacts = Join-Path $PSScriptRoot 'artifacts'
$name = "MoonlightTailscaleEnterprise-$Arch"
$stage = Join-Path $artifacts $name
$zip = "$stage.zip"

Remove-Item -Recurse -Force $stage, $zip, "$zip.sha256" -ErrorAction SilentlyContinue
& $dotnet publish $proj -c Release -r "win-$Arch" --self-contained true `
    -p:PublishSingleFile=true -p:IncludeNativeLibrariesForSelfExtract=false -p:EnableCompressionInSingleFile=true `
    -p:DebugType=none -p:Version=$Version -o $stage --nologo
if ($LASTEXITCODE -ne 0) { throw 'Build failed' }

# Install.cmd just runs the app's built-in per-user installer (no PowerShell, no policy bypass).
Set-Content -Path (Join-Path $stage 'Install.cmd') -Encoding ascii -Value @'
@echo off
"%~dp0MoonlightTailscaleEnterprise.exe" --install
'@
Copy-Item (Join-Path $PSScriptRoot 'docs\company.example.json') (Join-Path $stage 'company.example.json')

Compress-Archive -Path (Join-Path $stage '*') -DestinationPath $zip
$hash = (Get-FileHash $zip -Algorithm SHA256).Hash.ToLowerInvariant()
Set-Content -Path "$zip.sha256" -Encoding ascii -Value "$hash  $name.zip"
$mb = [math]::Round((Get-Item $zip).Length / 1MB, 1)
Write-Host "Created $zip ($mb MB)" -ForegroundColor Green
Write-Host "SHA-256 $hash"
