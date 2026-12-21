[CmdletBinding()]
param([Parameter(Mandatory)][string]$Package)
$ErrorActionPreference = 'Stop'
$installer = Join-Path (Resolve-Path -LiteralPath $Package).Path 'Install.ps1'
$root = Join-Path $PSScriptRoot ("..\.local\InstallTest-" + [Guid]::NewGuid().ToString("N"))
$test = (New-Item -Path $root -ItemType Directory -Force).FullName
$oldData = $env:LOCALAPPDATA
try {
    $env:LOCALAPPDATA = $test
    $programs = Join-Path $test 'Programs'
    $homeFolder = Join-Path $test 'MyMuse'
    $link = Join-Path $programs 'MyMuse.lnk'
    $shell = New-Object -ComObject WScript.Shell
    & $installer -ShortcutFolder $programs
    $prior = $shell.CreateShortcut($link).TargetPath
    if (!(Test-Path -LiteralPath $prior)) { throw 'Missing first launcher target' }
    Write-Output 'PASS first offline install'

    $db = Join-Path $homeFolder 'history.db'
    Set-Content -LiteralPath $db -Value 'test-only-original-data'
    $digest = (Get-FileHash -LiteralPath $db).Hash
    & $installer -ShortcutFolder $programs
    $current = $shell.CreateShortcut($link).TargetPath
    if ($prior -eq $current -or !(Test-Path -LiteralPath $prior) -or !(Test-Path -LiteralPath $current)) { throw 'Version switch failed' }
    $snapshot = Join-Path $homeFolder ("backups\" + (Split-Path (Split-Path $current) -Leaf))
    if ((Get-FileHash -LiteralPath (Join-Path $snapshot 'history.db')).Hash -ne $digest) { throw 'Data backup mismatch' }
    if ($shell.CreateShortcut((Join-Path $snapshot 'MyMuse.lnk')).TargetPath -ne $prior) { throw 'Launcher backup mismatch' }
    Write-Output 'PASS version switch and pre-update backups'

    $bad = New-Item -ItemType Directory -Path (Join-Path $test 'bad')
    Copy-Item -LiteralPath $installer -Destination $bad.FullName
    Set-Content -LiteralPath (Join-Path $bad.FullName 'README.md') -Value 'damaged'
    Set-Content -LiteralPath (Join-Path $bad.FullName 'SHA256SUMS') -Value (('0' * 64) + '  README.md')
    try {
        & (Join-Path $bad.FullName 'Install.ps1') -ShortcutFolder $programs
        throw 'Incorrectly accepted damaged files'
    } catch { if ($_.Exception.Message -notlike 'Hash mismatch*') { throw } }
    if (($shell.CreateShortcut($link).TargetPath -ne $current) -or (Get-FileHash -LiteralPath $db).Hash -ne $digest) { throw 'Update changed live install' }
    Write-Output 'PASS damaged update leaves old shortcut and data intact'
} finally { $env:LOCALAPPDATA = $oldData }
