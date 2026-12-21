[CmdletBinding()]
param(
    [string]$ShortcutFolder = [Environment]::GetFolderPath('Programs')
)
$ErrorActionPreference = 'Stop'
$homeFolder = Join-Path $env:LOCALAPPDATA 'MyMuse'
$version = [Guid]::NewGuid().ToString('N')
$target = Join-Path $homeFolder "versions\$version"
$backup = Join-Path $homeFolder "backups\$version"
$shortcutPath = Join-Path $ShortcutFolder 'MyMuse.lnk'
$pending = Join-Path $ShortcutFolder "MyMuse-$version.lnk"
$previous = Join-Path $ShortcutFolder "MyMuse-$version.previous.lnk"

if (Get-Process -Name MyMuse -ErrorAction SilentlyContinue) {
    throw 'Close MyMuse before installing an update.'
}
$entries = @{}
foreach ($line in Get-Content -LiteralPath "$PSScriptRoot\SHA256SUMS" -Encoding UTF8) {
    $hash, $relative = $line -split '  ', 2
    if ($hash -notmatch '^[0-9A-F]{64}$' -or !$relative -or $relative -match '\.\.|:|^[/\\]' -or $entries.ContainsKey($relative)) {
        throw 'Invalid manifest entry'
    }
    $file = Join-Path $PSScriptRoot $relative
    if ((Get-FileHash -LiteralPath $file).Hash -ne $hash) { throw "Hash mismatch: $relative" }
    $entries[$relative] = $hash
}
if (!$entries.ContainsKey('MyMuse.exe') -or !$entries.ContainsKey('MyMuse.dll')) { throw 'Incomplete manifest' }

# Keep the previous version and launcher active until the staged app passes the offline probe.
New-Item -ItemType Directory -Path $target -Force | Out-Null
foreach ($relative in $entries.Keys) {
    $out = Join-Path $target $relative
    New-Item -ItemType Directory -Force -Path (Split-Path -Parent $out) | Out-Null
    Copy-Item -LiteralPath (Join-Path $PSScriptRoot $relative) -Destination $out
    if ((Get-FileHash -LiteralPath $out).Hash -ne $entries[$relative]) { throw "Copy failed: $relative" }
}
$exe = Join-Path $target 'MyMuse.exe'
$probe = Start-Process -FilePath $exe -ArgumentList '--verify-install' -WorkingDirectory $target -WindowStyle Hidden -PassThru
try {
    if (!$probe.WaitForExit(30000)) { $probe.Kill(); throw 'Startup test timed out' }
    if ($probe.ExitCode -ne 0) { throw 'Startup test failed. Previous launcher unchanged.' }
} finally { $probe.Dispose() }

if (Get-Process -Name MyMuse -ErrorAction SilentlyContinue) { throw 'Close MyMuse and retry.' }
New-Item -ItemType Directory -Path $backup -Force | Out-Null
foreach ($name in 'settings.json', 'settings.json.bak', 'history.db', 'history.db-wal', 'history.db-journal') {
    $source = Join-Path $homeFolder $name
    if (!(Test-Path -LiteralPath $source -PathType Leaf)) { continue }
    $destination = Join-Path $backup $name
    Copy-Item -LiteralPath $source -Destination $destination
    if ((Get-FileHash -LiteralPath $source).Hash -ne (Get-FileHash -LiteralPath $destination).Hash) {
        throw 'Data changed during backup. Previous launcher unchanged.'
    }
}

New-Item -ItemType Directory -Path $ShortcutFolder -Force | Out-Null
$shell = New-Object -ComObject WScript.Shell
$shortcut = $shell.CreateShortcut($pending)
$shortcut.TargetPath = $exe
$shortcut.WorkingDirectory = $target
$shortcut.Save()
if ($shell.CreateShortcut($pending).TargetPath -ne $exe) { throw 'Shortcut test failed' }
if (Test-Path -LiteralPath $shortcutPath) {
    Copy-Item -LiteralPath $shortcutPath -Destination (Join-Path $backup 'MyMuse.lnk')
    [IO.File]::Replace($pending, $shortcutPath, $previous)
    try {
        if ($shell.CreateShortcut($shortcutPath).TargetPath -ne $exe) { throw 'Shortcut verification failed' }
    } catch {
        [IO.File]::Replace($previous, $shortcutPath, $pending)
        throw
    }
    Remove-Item -LiteralPath $previous
} else {
    [IO.File]::Move($pending, $shortcutPath)
}
Write-Output "Installed MyMuse in $target"
Write-Output "Pre-update backup: $backup"
