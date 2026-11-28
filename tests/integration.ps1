# Integration tests: runs BigTool.exe against your own copy of EA SPORTS Cricket 07.
# Reads the game folder; writes only under test-output\. Run:
#   powershell -ExecutionPolicy Bypass -File tests\integration.ps1 [-GameDir "<game folder>"] [-PatchDir "<Gameplay Patch V5.0 folder>"]
# -GameDir defaults to the folder BigTool's own settings point at (BigTool config).
# -PatchDir is optional; checks that need the patch print SKIP without it.
param([string]$GameDir, [string]$PatchDir)
$ErrorActionPreference = 'Stop'
$root = Split-Path -Parent $PSScriptRoot
$exe  = Join-Path $root 'BigTool.exe'
$out  = Join-Path $root 'test-output\integration'
if (-not (Test-Path -LiteralPath $exe)) { Write-Output "ERROR: $exe not found; run build.cmd first"; exit 1 }

# Find the game folder with the user's normal settings, before switching to the test home.
if (-not $GameDir) {
    Remove-Item Env:BIGTOOL_HOME -ErrorAction SilentlyContinue
    $cfgLine = (& $exe config) | Where-Object { $_ -match '^game: (.+) \(from ' } | Select-Object -First 1
    if ($cfgLine -match '^game: (.+) \(from ') { $GameDir = $Matches[1] }
}
if (-not $GameDir -or -not (Test-Path -LiteralPath (Join-Path $GameDir 'Data\data.gob'))) {
    Write-Output 'ERROR: no game folder; pass -GameDir "<folder that contains Data\data.gob>"'; exit 1
}
$gob   = Join-Path $GameDir 'Data\data.gob'
$audio = Join-Path $GameDir 'Audio\ambient.big'

if (Test-Path $out) { Remove-Item -Recurse -Force $out }
New-Item -ItemType Directory -Force $out | Out-Null
# The test home gets its own settings first, so no command can ever fall back to "game unknown".
$env:BIGTOOL_HOME = Join-Path $out 'home'
New-Item -ItemType Directory -Force $env:BIGTOOL_HOME | Out-Null
$settings = @('# BigTool settings (integration test)', "game=$GameDir")
if ($PatchDir) { $settings += "protect=$PatchDir" }
$settings | Set-Content -Encoding UTF8 (Join-Path $env:BIGTOOL_HOME 'bigtool-settings.txt')

$script:failed = 0
function Pass($name) { Write-Host "PASS $name" }
function Fail($name, $detail) { Write-Host "FAIL ${name}: $detail"; $script:failed++ }
function Skip($name, $why) { Write-Host "SKIP ${name}: $why" }

function Invoke-Tool {
    param([string[]]$ToolArgs)
    $stdoutFile = Join-Path $out 'last-stdout.txt'
    $stderrFile = Join-Path $out 'last-stderr.txt'
    $p = Start-Process -FilePath $exe -ArgumentList ($ToolArgs | ForEach-Object { '"' + $_ + '"' }) -NoNewWindow -Wait -PassThru `
        -RedirectStandardOutput $stdoutFile -RedirectStandardError $stderrFile
    [pscustomobject]@{ Code = $p.ExitCode; Out = (Get-Content -Raw $stdoutFile); Err = (Get-Content -Raw $stderrFile) }
}

function Test-RoundTrip($name, $archive) {
    $dir = Join-Path $out $name
    $rebuilt = Join-Path $out "$name-rebuilt.big"
    $x = Invoke-Tool @('extract', $archive, $dir, '--raw')
    if ($x.Code -ne 0) { Fail $name "extract failed: $($x.Err)"; return $null }
    $p = Invoke-Tool @('pack', $dir, $rebuilt)
    if ($p.Code -ne 0) { Fail $name "pack failed: $($p.Err)"; return $null }
    $v = Invoke-Tool @('verify', $archive, $rebuilt)
    if ($v.Code -eq 0 -and $v.Out -match 'RESULT: same contents, byte-identical') { Pass $name }
    else { Fail $name "verify said: $($v.Out.Trim()) $($v.Err)" }
    return $dir
}

# Record the game folder so we can prove it is unchanged at the end.
function Get-Snapshot {
    $dirs = @($GameDir); if ($PatchDir) { $dirs += $PatchDir }
    foreach ($d in $dirs) { Get-ChildItem -LiteralPath $d -Recurse -File | ForEach-Object { $_.FullName + '|' + $_.Length + '|' + $_.LastWriteTimeUtc.Ticks } }
}
$before = Get-Snapshot

# The game's own config archive (configs/configs), stored compressed inside data.gob in every copy of the game.
$cfgName = '2bb7ad25c9aa96dc7b6f670d84a4df83.big'
$stockDir = Join-Path $out 'stock'
$x = Invoke-Tool @('extract', $gob, $stockDir, '--filter', '2bb7ad25c9aa96dc7b6f670d84a4df83')
$stockCfg = Join-Path $stockDir $cfgName
if ($x.Code -eq 0 -and (Test-Path -LiteralPath $stockCfg)) { Pass 'Extract-StockConfig' } else { Fail 'Extract-StockConfig' "$($x.Out) $($x.Err)" }

# 1-3. Byte-identical round trips.
$stockCfgDir = Test-RoundTrip 'RoundTrip-StockConfig' $stockCfg
if ($stockCfgDir) {
    $files = @(Get-ChildItem -LiteralPath $stockCfgDir -File | Where-Object Name -ne '_manifest.txt')
    if ($files.Count -eq 25 -and (Test-Path -LiteralPath (Join-Path $stockCfgDir 'field_physics.cfg'))) { Pass 'StockConfig-Contents' }
    else { Fail 'StockConfig-Contents' "files=$($files.Count)" }
}
if ($PatchDir) {
    $patchCfgDir = Test-RoundTrip 'RoundTrip-PatchConfig' (Join-Path $PatchDir $cfgName)
    if ($patchCfgDir) {
        $first = (Get-Content -LiteralPath (Join-Path $patchCfgDir 'field_physics.cfg') -TotalCount 3) -join "`n"
        if ($first -match '; Hard') { Pass 'PatchConfig-Contents' } else { Fail 'PatchConfig-Contents' "first=$first" }
    }
} else { Skip 'RoundTrip-PatchConfig' 'no -PatchDir'; Skip 'PatchConfig-Contents' 'no -PatchDir' }
if (Test-Path -LiteralPath $audio) { Test-RoundTrip 'RoundTrip-Audio' $audio | Out-Null } else { Skip 'RoundTrip-Audio' "no $audio" }

# 4. List all of data.gob quickly and consistently.
$sw = [Diagnostics.Stopwatch]::StartNew()
$l = Invoke-Tool @('list', $gob)
$sw.Stop()
if ($l.Code -eq 0 -and $l.Out.TrimEnd() -match '(\d+) of (\d+) entries$' -and $Matches[1] -eq $Matches[2] -and [int]$Matches[1] -gt 0 -and $sw.Elapsed.TotalSeconds -lt 10) {
    Pass "List-DataGob ($($Matches[1]) entries, $([int]$sw.Elapsed.TotalMilliseconds) ms)"
} else { Fail 'List-DataGob' "code=$($l.Code) seconds=$($sw.Elapsed.TotalSeconds) tail=$(($l.Out -split "`n")[-2])" }
$unpacked = @{}
foreach ($line in ($l.Out -split "`r?`n")) { $c = $line -split "`t"; if ($c.Count -ge 5) { $unpacked[$c[1]] = $c[4] } }

# 5. Batch extract with --names-file: the patch's 398 shot files if the patch is given, else 50 compressed XML entries.
if ($PatchDir) {
    $check = 'Extract-ShotFiles'
    $names = @(Get-ChildItem -LiteralPath $PatchDir -Filter *.xml | Where-Object { $_.Name -notlike '* (2)*' } |
        Where-Object { (Get-Content -LiteralPath $_.FullName -TotalCount 1) -match '<ShotAttributes>' } | ForEach-Object Name)
    $expected = 398
} else {
    Skip 'Extract-ShotFiles' 'no -PatchDir'
    $check = 'Extract-RefPackXml'
    $names = @(($l.Out -split "`r?`n") | ForEach-Object { $c = $_ -split "`t"; if ($c.Count -ge 5 -and $c[1] -like '*.xml' -and $c[3] -eq 'refpack') { $c[1] } } |
        Select-Object -Unique -First 50)
    $expected = 50
}
$namesFile = Join-Path $out 'batch-names.txt'
$names | Set-Content -Encoding ASCII $namesFile
$batchDir = Join-Path $out 'batch'
$x = Invoke-Tool @('extract', $gob, $batchDir, '--names-file', $namesFile)
$bad = @()
foreach ($n in $names) {
    $f = Join-Path $batchDir $n
    if (-not (Test-Path -LiteralPath $f)) { $bad += "$n missing"; continue }
    if ($PatchDir -and (Get-Content -LiteralPath $f -TotalCount 1) -notmatch '<ShotAttributes>') { $bad += "$n not ShotAttributes" }
    if ([string](Get-Item -LiteralPath $f).Length -ne $unpacked[$n]) { $bad += "$n size $((Get-Item -LiteralPath $f).Length) vs $($unpacked[$n])" }
}
if ($names.Count -eq $expected -and $x.Code -eq 0 -and $x.Out -match "$expected files extracted" -and $bad.Count -eq 0) { Pass $check }
else { Fail $check "names=$($names.Count) code=$($x.Code) problems=$($bad.Count) $($bad | Select-Object -First 3) $($x.Err)" }

# 6. Name recovery finds the three marker models.
$nb = Invoke-Tool @('names', 'build')
$f = Invoke-Tool @('find', 'marker')
$want = 'misc/models/ballmarker', 'misc/models/bowlmarker', 'misc/models/playermarker'
$missing = $want | Where-Object { $f.Out -notmatch [regex]::Escape($_) }
if ($nb.Code -eq 0 -and $nb.Out -match '^(\d+) names recovered' -and [int]$Matches[1] -ge 3 -and -not $missing) { Pass "Names-Build ($($nb.Out.Trim()))" }
else { Fail 'Names-Build' "build=$($nb.Out.Trim()) $($nb.Err) missing=$missing" }

# 7. Install then undo, against a fake game folder whose name has spaces and brackets.
$fake = Join-Path $out 'fake game (TM)'
New-Item -ItemType Directory -Force (Join-Path $fake 'Data') | Out-Null
Copy-Item -LiteralPath $stockCfg (Join-Path $fake 'Data\data.gob')
$fakeBefore = Get-ChildItem -LiteralPath $fake -Recurse -File | ForEach-Object { $_.FullName + '|' + (Get-FileHash -LiteralPath $_.FullName).Hash }
$one = Join-Path $batchDir $names[0]
$i = Invoke-Tool @('install', $one, '--game', $fake)
$installedOk = Test-Path -LiteralPath (Join-Path $fake $names[0])
$u = Invoke-Tool @('uninstall', '--last', '--game', $fake)
$fakeAfter = Get-ChildItem -LiteralPath $fake -Recurse -File | ForEach-Object { $_.FullName + '|' + (Get-FileHash -LiteralPath $_.FullName).Hash }
if ($i.Code -eq 0 -and $installedOk -and $i.Out -match 'WARNING: .* is not an entry in data.gob' -and $u.Code -eq 0 -and
    -not (Compare-Object @($fakeBefore) @($fakeAfter))) { Pass 'Install-Undo' }
else { Fail 'Install-Undo' "install=$($i.Code) $($i.Err) installed=$installedOk uninstall=$($u.Code) $($u.Err)" }

# 8. Refuses to extract into the real game folder (and into the patch folder, which the test settings protect).
# The source archive deliberately doesn't exist: the refusal comes first, so if protection ever broke,
# the command would fail with "file not found" rather than write into a real folder.
$noSuch = Join-Path $out 'no-such-archive.big'
$target = Join-Path $GameDir 'bigtool-test'
$r = Invoke-Tool @('extract', $noSuch, $target)
if ($r.Code -eq 1 -and $r.Err -match 'refusing to write inside the game folder' -and -not (Test-Path -LiteralPath $target)) { Pass 'Refuse-GameFolder' }
else { Fail 'Refuse-GameFolder' "code=$($r.Code) err=$($r.Err)" }
if ($PatchDir) {
    $pt = Join-Path $PatchDir 'bigtool-test'
    $r = Invoke-Tool @('extract', $noSuch, $pt)
    if ($r.Code -eq 1 -and $r.Err -match 'refusing to write inside a protected folder' -and -not (Test-Path -LiteralPath $pt)) { Pass 'Refuse-Protected' }
    else { Fail 'Refuse-Protected' "code=$($r.Code) err=$($r.Err)" }
}

# The real game folder (and patch folder, if given) must be exactly as it was.
$after = Get-Snapshot
if (-not (Compare-Object @($before) @($after))) { Pass 'GameFolder-Unchanged' } else { Fail 'GameFolder-Unchanged' 'files changed' }

if ($script:failed -eq 0) { Write-Output 'integration: all checks passed'; exit 0 }
Write-Output "integration: $script:failed checks failed"; exit 1
