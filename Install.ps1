$ErrorActionPreference = 'Stop'
$root=Join-Path $env:LOCALAPPDATA 'MyMuse\versions'
$target=Join-Path $root ([Guid]::NewGuid().ToString('N'))
New-Item -ItemType Directory -Path $target -Force | Out-Null
foreach($line in Get-Content -LiteralPath "$PSScriptRoot\SHA256SUMS" -Encoding UTF8){
    $hash,$relative=$line -split '  ',2
    if ($relative -match '\.\.|:|^[/\\]'){throw 'Invalid path'}
    $file=Join-Path $PSScriptRoot $relative
    if((Get-FileHash -LiteralPath $file).Hash -ne $hash){throw "Hash mismatch $relative"}
    $out=Join-Path $target $relative
    New-Item -ItemType Directory -Force -Path (Split-Path -Parent $out) | Out-Null
    Copy-Item -LiteralPath $file -Destination $out
}
$shortcut=(New-Object -ComObject WScript.Shell).CreateShortcut((Join-Path ([Environment]::GetFolderPath('Programs')) 'MyMuse.lnk'))
$shortcut.TargetPath=Join-Path $target 'MyMuse.exe'
$shortcut.WorkingDirectory=$target
$shortcut.Save()
Write-Output "Installed MyMuse in $target"
