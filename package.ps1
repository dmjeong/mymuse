$ErrorActionPreference = 'Stop'
Set-Location -LiteralPath $PSScriptRoot
$version = (git rev-parse --short HEAD)
$dest = Join-Path $PSScriptRoot "dist\MyMuse-$version"
if(Test-Path $dest){throw "Already packaged: $dest"}
dotnet publish MyMuse.csproj -c Release -r win-x64 --self-contained true -o $dest -p:DebugType=None
if($LASTEXITCODE -ne 0){throw 'publish failed'}
Copy-Item README.md,Install.ps1 -Destination $dest
Get-ChildItem -LiteralPath $dest -File -Recurse | ForEach-Object {
    "$((Get-FileHash -LiteralPath $_.FullName).Hash)  $($_.FullName.Substring($dest.Length+1))"
} | Set-Content -LiteralPath "$dest\SHA256SUMS" -Encoding UTF8
Compress-Archive -Path "$dest\*" -DestinationPath "$dest.zip"
Get-FileHash "$dest.zip"
