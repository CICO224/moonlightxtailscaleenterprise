# Returns the path of a dotnet.exe that has an SDK installed.
function Find-DotnetSdk {
    $candidates = @(
        (Join-Path $env:LOCALAPPDATA 'Microsoft\dotnet-sdk\dotnet.exe'),
        (Join-Path $env:ProgramFiles 'dotnet\dotnet.exe')
    )
    $cmd = Get-Command dotnet -ErrorAction SilentlyContinue
    if ($cmd) { $candidates += $cmd.Source }
    foreach ($c in $candidates) {
        if ((Test-Path $c) -and (& $c --list-sdks 2>$null)) { return $c }
    }
    throw @'
.NET 10 SDK not found. Install it (no admin needed) with:
  Invoke-WebRequest https://dot.net/v1/dotnet-install.ps1 -OutFile dotnet-install.ps1
  .\dotnet-install.ps1 -Channel 10.0 -InstallDir "$env:LOCALAPPDATA\Microsoft\dotnet-sdk" -NoPath
'@
}
