# Optional per-user installation. No elevation, service, firewall changes or startup tasks.
$ErrorActionPreference = 'Stop'
$source = Join-Path $PSScriptRoot 'RemoteDesk.Desktop.exe'
$hash = (Get-Content (Join-Path $PSScriptRoot 'RemoteDesk.Desktop.sha256') -Raw).Trim()
if ($hash -ne (Get-FileHash $source -Algorithm SHA256).Hash) { throw 'File checksum mismatch. Installation stopped.' }
$dir = Join-Path $env:LOCALAPPDATA 'Programs\RemoteDesk'
$exe = Join-Path $dir 'RemoteDesk.Desktop.exe'
$shortcut = Join-Path ([Environment]::GetFolderPath('Programs')) 'RemoteDesk.lnk'
if ((Test-Path $exe) -or (Test-Path $shortcut)) { throw 'RemoteDesk is already present. Uninstall it first.' }
New-Item -ItemType Directory -Force -Path $dir | Out-Null
Copy-Item -LiteralPath $source -Destination $exe
Copy-Item -LiteralPath (Join-Path $PSScriptRoot 'Uninstall.ps1') -Destination $dir
$menu = (New-Object -ComObject WScript.Shell).CreateShortcut($shortcut)
$menu.TargetPath = $exe
$menu.WorkingDirectory = $dir
$menu.Save()
Write-Host "Installed RemoteDesk in $dir. Start it from the Start menu."
