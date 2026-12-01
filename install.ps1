# Developer helper: build from source and install on this PC (needs the .NET 10 SDK).
#   powershell -File .\install.ps1
$ErrorActionPreference = 'Stop'

. (Join-Path $PSScriptRoot 'tools\find-dotnet.ps1')
$dotnet = Find-DotnetSdk

$proj = Join-Path $PSScriptRoot 'src\MoonlightTailscaleEnterprise\MoonlightTailscaleEnterprise.csproj'
$out = Join-Path $PSScriptRoot 'artifacts\local'

& $dotnet publish $proj -c Release -r win-x64 --self-contained false -p:PublishSingleFile=true -o $out --nologo
if ($LASTEXITCODE -ne 0) { throw 'Build failed' }

& (Join-Path $out 'MoonlightTailscaleEnterprise.exe') --install
