[CmdletBinding()]
param([switch]$CheckStartup)
$ErrorActionPreference = 'Stop'
$root = Split-Path $PSScriptRoot -Parent
$out = Join-Path $root 'artifacts/win-x64'
$zip = Join-Path $root 'artifacts/RemoteDesk-win-x64.zip'
$exe = Join-Path $out 'RemoteDesk.Desktop.exe'
Push-Location $root
try {
    dotnet publish src/RemoteDesk.Desktop -c Release -r win-x64 --self-contained true -p:PublishSingleFile=true -p:IncludeNativeLibrariesForSelfExtract=true -p:DebugType=none -m:1 --disable-build-servers -o $out
    if ($LASTEXITCODE -ne 0) { throw 'Publish failed' }
    if ($CheckStartup) {
        $app = Start-Process -FilePath $exe -PassThru
        try {
            $deadline = [DateTime]::UtcNow.AddSeconds(45)
            do {
                Start-Sleep -Milliseconds 250
                $app.Refresh()
                if ($app.HasExited) { throw 'RemoteDesk exited during startup' }
            } until ($app.MainWindowTitle -eq 'RemoteDesk' -or [DateTime]::UtcNow -gt $deadline)
            if ($app.MainWindowTitle -ne 'RemoteDesk') { throw 'Main window did not appear' }
            if (-not $app.CloseMainWindow() -or -not $app.WaitForExit(10000) -or $app.ExitCode -ne 0) {
                throw 'RemoteDesk did not close cleanly'
            }
        } finally {
            if (-not $app.HasExited) { $app.Kill() }
            $app.Dispose()
        }
    }
    Copy-Item @('deployment/Install.ps1','deployment/Uninstall.ps1','docs/Two-PC-test.md','README.md') $out
    (Get-FileHash $exe -Algorithm SHA256).Hash | Set-Content (Join-Path $out 'RemoteDesk.Desktop.sha256') -Encoding ascii
    $files = 'RemoteDesk.Desktop.exe','RemoteDesk.Desktop.sha256','Install.ps1','Uninstall.ps1','Two-PC-test.md','README.md'
    Compress-Archive -Path ($files | ForEach-Object { Join-Path $out $_ }) -DestinationPath $zip -Force
    Get-FileHash $zip -Algorithm SHA256
} finally {
    Pop-Location
}
