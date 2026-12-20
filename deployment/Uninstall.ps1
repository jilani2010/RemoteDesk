$ErrorActionPreference = 'Stop'
$dir = Join-Path $env:LOCALAPPDATA 'Programs\RemoteDesk'
$exe = Join-Path $dir 'RemoteDesk.Desktop.exe'
$shortcut = Join-Path ([Environment]::GetFolderPath('Programs')) 'RemoteDesk.lnk'
if (Test-Path $shortcut) {
    $link = (New-Object -ComObject WScript.Shell).CreateShortcut($shortcut)
    if ($link.TargetPath -eq $exe) { Remove-Item -LiteralPath $shortcut }
}
foreach ($path in @($exe, (Join-Path $dir 'Uninstall.ps1'))) {
    if (Test-Path -LiteralPath $path) { Remove-Item -LiteralPath $path }
}
if ((Test-Path $dir) -and -not (Get-ChildItem -LiteralPath $dir -Force)) { Remove-Item -LiteralPath $dir }
Write-Host 'RemoteDesk removed. Local device ID and event logs were retained.'
