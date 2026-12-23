# Optional portable Windows x64 runtime. No service, global PATH or WSL changes.
$ErrorActionPreference = 'Stop'
$folder = Join-Path $PSScriptRoot '../.local/redis-win'
$zip = Join-Path $PSScriptRoot '../.local/redis-win.zip'
$hash = '885BBE7C561448D65B7330A74B173A215A9003EF6299EAF765D6E0F9F775C16A'
if (Test-Path (Join-Path $folder 'Redis-8.12.2-Windows-x64-msys2/redis-server.exe')) {
    Write-Output 'Redis executable already present. Existing installation left untouched.'
    return
}
New-Item -ItemType Directory -Force -Path $folder | Out-Null
Invoke-WebRequest 'https://github.com/redis-windows/redis-windows/releases/download/8.12.2/Redis-8.12.2-Windows-x64-msys2.zip' -OutFile $zip
if ((Get-FileHash -LiteralPath $zip -Algorithm SHA256).Hash -ne $hash) { throw 'Redis archive checksum mismatch' }
Expand-Archive -LiteralPath $zip -DestinationPath $folder
