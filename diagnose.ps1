# RobusterHomeLoader diagnostics.
# Produces diag-report.txt next to this script. No Cyrillic literals on purpose:
# the repo path contains them and PowerShell 5.1 mis-decodes BOM-less UTF-8.

$ErrorActionPreference = 'Continue'
$Root       = $PSScriptRoot
$Report     = Join-Path $Root 'diag-report.txt'
$OfficialDir = 'G:\SteamLibrary\steamapps\common\Space Station 14 Playtest'
$TestServer  = 'ss14s://s1.deadspace14.net'

Set-Content -Path $Report -Value '' -Encoding UTF8

function W([string]$text) { Add-Content -Path $Report -Value $text -Encoding UTF8 }
function Section([string]$title) {
    W ''
    W '==============================================================='
    W "  $title"
    W '==============================================================='
}

function Get-AsciiHead([string]$path, [int]$bytes) {
    try {
        $len = [Math]::Min($bytes, (New-Object System.IO.FileInfo $path).Length)
        $fs  = [System.IO.File]::OpenRead($path)
        $buf = New-Object byte[] $len
        [void]$fs.Read($buf, 0, $len)
        $fs.Close()
        return [System.Text.Encoding]::ASCII.GetString($buf)
    } catch { return '' }
}

W "RobusterHomeLoader diagnostics"
W "Generated : $(Get-Date -Format 'yyyy-MM-dd HH:mm:ss')"
W "Repo root : $Root"
W "Computer  : $env:COMPUTERNAME / $env:USERNAME"

# ---------------------------------------------------------------- toolchain
Section '1. Toolchain'
try {
    $dotnet = & dotnet --version 2>&1
    W "dotnet SDK      : $dotnet"
    $sdks = & dotnet --list-sdks 2>&1
    W "installed SDKs  :"
    foreach ($line in $sdks) { W "  $line" }
} catch {
    W "dotnet NOT available: $_"
}
foreach ($exe in @('sqlite3.exe', 'git.exe')) {
    $cmd = Get-Command $exe -ErrorAction SilentlyContinue
    W "$exe : $(if ($cmd) { $cmd.Source } else { 'NOT FOUND in PATH' })"
}

# ---------------------------------------------------- official launcher install
Section '2. Official launcher install folder'
if (Test-Path $OfficialDir) {
    W "FOUND: $OfficialDir"
    Get-ChildItem -Force $OfficialDir | ForEach-Object {
        if ($_.PSIsContainer) { W "  DIR   $($_.Name)" }
        else { W "  FILE  $($_.Name)  ($($_.Length) bytes)" }
    }
    W '  -- one level deeper --'
    Get-ChildItem -Force $OfficialDir -Directory | ForEach-Object {
        $kids = Get-ChildItem -Force $_.FullName -ErrorAction SilentlyContinue | Select-Object -First 12
        W "  [$($_.Name)]"
        foreach ($k in $kids) { W "      $(if ($k.PSIsContainer) { 'DIR ' } else { 'FILE' }) $($k.Name)" }
    }
    $ver = Join-Path $OfficialDir 'version.txt'
    if (Test-Path $ver) { W "  version.txt: $(Get-Content $ver -Raw)" }
} else {
    W "NOT FOUND: $OfficialDir"
    W 'Scanning other Steam libraries for the playtest install...'
    foreach ($drive in @('C:', 'D:', 'E:', 'F:', 'G:', 'H:')) {
        $common = Join-Path $drive 'SteamLibrary\steamapps\common'
        if (-not (Test-Path $common)) { continue }
        Get-ChildItem -Force $common -Directory -ErrorAction SilentlyContinue |
            Where-Object { $_.Name -match 'Space.?Station|SS14|DeltaV|Goob|Station' } |
            ForEach-Object { W "  CANDIDATE: $($_.FullName)" }
    }
}

# ---------------------------------------------------- official launcher storage
Section '3. Official launcher storage (accounts)'
$roots = @($env:APPDATA, $env:LOCALAPPDATA)
foreach ($root in $roots) {
    if (-not $root -or -not (Test-Path $root)) { continue }
    W "ROOT: $root"
    Get-ChildItem -Force $root -Directory -ErrorAction SilentlyContinue |
        Where-Object { $_.Name -match 'SS14|Space.?Station|Robust' } |
        ForEach-Object {
            W "  DIR $($_.FullName)"
            Get-ChildItem -Force $_.FullName -ErrorAction SilentlyContinue | Select-Object -First 25 | ForEach-Object {
                $tag = if ($_.PSIsContainer) { 'DIR ' } else { 'FILE' }
                W "        $tag $($_.Name)  $($_.Length)"
            }
            # one level deeper, databases only
            Get-ChildItem -Force -Recurse $_.FullName -Depth 2 -Include '*.db', '*.sqlite', '*.sqlite3', '*.json' -ErrorAction SilentlyContinue |
                Select-Object -First 15 | ForEach-Object { W "        DB? $($_.FullName)  $($_.Length)" }
        }
}
W 'Explicit candidate files:'
$candidates = @(
    (Join-Path $env:APPDATA 'SS14.Launcher\launcher.db'),
    (Join-Path $env:APPDATA 'Space Station 14 Playtest\launcher.db'),
    (Join-Path $env:LOCALAPPDATA 'Space Station 14 Playtest\launcher.db'),
    (Join-Path $env:APPDATA 'Space Station 14\launcher.db'),
    (Join-Path $env:LOCALAPPDATA 'SS14.Launcher\launcher.db')
)
foreach ($c in $candidates) { W "  $(if (Test-Path $c) { 'EXISTS' } else { 'missing ' })  $c" }

# ------------------------------------------------------------ schema sniffing
Section '4. Table schema inside launcher databases'
$dbFiles = @()
foreach ($root in $roots) {
    if (-not $root -or -not (Test-Path $root)) { continue }
    $dbFiles += Get-ChildItem -Force -Recurse $root -Depth 3 -Filter '*.db' -ErrorAction SilentlyContinue |
        Where-Object { $_.FullName -match 'SS14|Space.?Station|Robust|launcher' }
}
$dbFiles += Get-ChildItem -Force -Recurse (Join-Path $env:LOCALAPPDATA 'RobusterHomeLoader') -Filter '*.db' -ErrorAction SilentlyContinue
$dbFiles = $dbFiles | Sort-Object -Unique FullName
if (-not $dbFiles) { W '  no candidate .db files' }
foreach ($db in $dbFiles) {
    W ''
    W "DB: $($db.FullName)  ($($db.Length) bytes)"
    $text = Get-AsciiHead $db.FullName (4 * 1024 * 1024)
    $tables = [regex]::Matches($text, 'CREATE\s+(?:TABLE|INDEX|UNIQUE)[^;]{0,500}')
    if ($tables.Count -eq 0) { W '  no CREATE statements in first 4 MB' }
    foreach ($m in ($tables | Select-Object -First 20)) {
        W '  SQL: ' + (($m.Value -replace '\s+', ' ').Substring(0, [Math]::Min(400, $m.Value.Length)))
    }
    $guids = [regex]::Matches($text, '[0-9a-fA-F]{8}-[0-9a-fA-F]{4}-[0-9a-fA-F]{4}-[0-9a-fA-F]{4}-[0-9a-fA-F]{12}') |
        Select-Object -Unique -First 8
    foreach ($g in $guids) { W "  GUID: $($g.Value)" }
    $dates = [regex]::Matches($text, '\d{4}-\d{2}-\d{2}[T ]\d{2}:\d{2}:\d{2}') | Select-Object -Unique -First 8
    foreach ($d in $dates) { W "  DATE: $($d.Value)" }
}

# ------------------------------------------------------------- Robuster data
Section '5. RobusterHomeLoader data'
$userData = Join-Path $env:APPDATA 'RobusterHomeLoader'
$localData = Join-Path $env:LOCALAPPDATA 'RobusterHomeLoader'
foreach ($dir in @($userData, $localData)) {
    W ''
    W "DIR: $dir  exists=$(Test-Path $dir)"
    if (-not (Test-Path $dir)) { continue }
    Get-ChildItem -Force $dir -ErrorAction SilentlyContinue | ForEach-Object {
        if ($_.PSIsContainer) {
            $size = (Get-ChildItem -Force -Recurse $_.FullName -File -ErrorAction SilentlyContinue |
                Measure-Object Length -Sum).Sum
            W ("  DIR   {0,-16} {1,10:N1} MB" -f $_.Name, ($(if ($size) { $size } else { 0 }) / 1MB))
        } else {
            W ("  FILE  {0,-16} {1,10:N1} MB" -f $_.Name, ($_.Length / 1MB))
        }
    }
}
W ''
W 'Engines on disk:'
Get-ChildItem -Force (Join-Path $localData 'engines') -ErrorAction SilentlyContinue | ForEach-Object { W "  $($_.Name)  $($_.Length)" }
W 'Mods on disk:'
Get-ChildItem -Force -Recurse (Join-Path $userData 'mods') -ErrorAction SilentlyContinue | ForEach-Object { W "  $($_.FullName)  $($_.Length)" }
W 'Own launcher.db accounts (printable rows):'
$ownDb = Join-Path $userData 'launcher.db'
if (Test-Path $ownDb) {
    $text = Get-AsciiHead $ownDb (2 * 1024 * 1024)
    foreach ($m in ([regex]::Matches($text, 'CREATE TABLE[^;]{0,400}') | Select-Object -First 5)) {
        W '  SQL: ' + (($m.Value -replace '\s+', ' '))
    }
    $names = [regex]::Matches($text, '(?i).savedpassword|tokenexpires|no such column') | Select-Object -First 5
    foreach ($m in $names) { W "  FLAG: $($m.Value)" }
} else {
    W "  missing: $ownDb"
}

# ------------------------------------------------------------------ logs
Section '6. Recent logs'
$logDir = Join-Path $userData 'logs'
if (Test-Path $logDir) {
    $logs = Get-ChildItem $logDir -Filter '*.log' -ErrorAction SilentlyContinue | Sort-Object LastWriteTime -Descending | Select-Object -First 4
    foreach ($log in $logs) {
        W ''
        W "--- $($log.Name)  (last 60 lines) ---"
        Get-Content $log.FullName -Tail 60 -ErrorAction SilentlyContinue | ForEach-Object { W "  $_" }
    }
} else {
    W "  no logs dir: $logDir"
}

# ------------------------------------------------------------------- network
Section '7. Hub / server reachability'
try {
    $url = 'https://hub.spacestation14.com/api/servers/info?url=' + [Uri]::EscapeDataString($TestServer)
    W "GET $url"
    $info = Invoke-RestMethod -Uri $url -TimeoutSec 20 -UserAgent 'SS14.Launcher/1.0.0 (RobusterHomeLoader-diag)'
    W ($info | ConvertTo-Json -Depth 6)
    if ($info.connect_address) {
        $uri = [Uri]($info.connect_address -replace '^ss14s?://', 'http://')
        W "TCP test $($uri.Host):$($uri.Port) ..."
        try {
            $ok = Test-NetConnection -ComputerName $uri.Host -Port $uri.Port -InformationLevel Quiet -WarningAction SilentlyContinue
            W "  result: $ok"
        } catch {
            $client = New-Object System.Net.Sockets.TcpClient
            $task = $client.ConnectAsync($uri.Host, $uri.Port)
            $done = $task.Wait(8000)
            W "  raw connect: ok=$done connected=$($client.Connected)"
            $client.Close()
        }
    }
} catch {
    W "  hub query FAILED: $_"
}
try {
    $manifest = Invoke-RestMethod -Uri 'https://robust-builds.cdn.spacestation14.com/manifest.json' -TimeoutSec 20
    W "engine manifest entries: $($manifest.PSObject.Properties.Name.Count)"
} catch {
    W "  engine manifest FAILED: $_"
}
try {
    $auth = Invoke-WebRequest -Uri 'https://auth.spacestation14.com/api/auth/ping' -TimeoutSec 20 -Method GET
    W "auth ping status: $($auth.StatusCode)"
} catch {
    W "auth ping reachable check: $($_.Exception.Response.StatusCode.value__) (a 4xx answer still means the host is reachable)"
}

W ''
W '==============================================================='
W 'END OF REPORT'
W "Send me this file: $Report"
W '==============================================================='

Write-Host "Done. Report written to: $Report"
