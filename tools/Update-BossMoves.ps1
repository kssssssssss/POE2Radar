[CmdletBinding()]
param(
    [string]$Cache = (Join-Path ([IO.Path]::GetTempPath()) 'Poe2DB-BossCache'),
    [switch]$Offline
)
$ErrorActionPreference = 'Stop'
$parser = Join-Path $PSScriptRoot 'boss_moves.py'
if (-not $Offline) {
    $slugs = & py -3 $parser --sources
    if ($LASTEXITCODE -ne 0 -or !$slugs) { throw 'Cannot read PoE2DB page list' }
    New-Item -ItemType Directory -Force -Path $Cache | Out-Null
    foreach ($slug in $slugs) {
        if ($slug -notmatch '^[a-zA-Z0-9_%]+$') { throw "Invalid page slug $slug" }
        $target = Join-Path $Cache "$slug.html"
        $page = Invoke-WebRequest -Uri "https://poe2db.tw/us/$slug" -TimeoutSec 25 -UseBasicParsing
        if ($page.Content -notmatch 'Show Path of Building Spectre.lua') { throw "Unexpected page $slug" }
        [IO.File]::WriteAllText($target, $page.Content, [Text.UTF8Encoding]::new($false))
        Start-Sleep -Milliseconds 900
    }
}
& py -3 $parser --cache $Cache
if ($LASTEXITCODE -ne 0) { throw 'PoE2DB validation failed. Existing catalog retained.' }
