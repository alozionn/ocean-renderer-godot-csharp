# Shared standard (D:/Programming/GameDev/architecture). How far each project is from the standard, and why.
#   tools/survey.ps1                         every project in projects.json, as a markdown report
#   tools/survey.ps1 -Project D:/path/game   one project
#   tools/survey.ps1 -Out report.md          write the report to a file
# check.ps1 runs it on its own project with -Brief (a few report lines) and -PassThru (to fail -Strict on main).
# Windows PowerShell 5.1 compatible: the git hooks run powershell.exe.
param([string[]]$Project, [switch]$Brief, [switch]$PassThru, [string]$Out)
$ErrorActionPreference = 'Continue'   # a report: a missing source repo or HEAD is information, not a failure
# Inside a git hook, git exports GIT_DIR and friends, which would point every git -C call at the hooked repo.
foreach ($v in 'GIT_DIR', 'GIT_INDEX_FILE', 'GIT_WORK_TREE', 'GIT_PREFIX') { Remove-Item "Env:$v" -ErrorAction SilentlyContinue }
$here = Split-Path $PSScriptRoot -Parent
$marker = '# ==== project:'
$baselineMarker = '# ---- baseline:'

$Project = @($Project | ForEach-Object { $_ -split ',' } | Where-Object { $_ })   # powershell -File passes "a,b"
if (-not $Project) {
    if (Test-Path "$here/VENDOR.txt") { $Project = @(Split-Path $here -Parent) }
    else { $Project = @((Get-Content "$here/projects.json" -Raw | ConvertFrom-Json).projects) }
}

function Get-OwnBlock([string]$text) {
    # The project's block of an .editorconfig, as (overrides, baseline) text.
    $at = $text.IndexOf($marker)
    if ($at -lt 0) { return @('', '') }
    $own = $text.Substring($at)
    $own = $own.Substring($own.IndexOf("`n") + 1)
    $cut = $own.IndexOf($baselineMarker)
    if ($cut -lt 0) { return @($own, '') }
    return @($own.Substring(0, $cut), $own.Substring($cut))
}

function Get-Settings([string]$block) {
    # Each "key = value" line with its section and the reason (a trailing or preceding # comment).
    $section = '*'; $comment = ''
    foreach ($line in ($block -split "`r?`n")) {
        $t = $line.Trim()
        if ($t -match '^\[(.+)\]$') { $section = $Matches[1]; $comment = ''; continue }
        if ($t.StartsWith('#')) { if (-not $t.StartsWith('# ----')) { $comment = $t.TrimStart('#', ' ') }; continue }
        if ($t -notmatch '^([^=#]+?)\s*=\s*([^#]*?)\s*(#\s*(.*))?$') { $comment = ''; continue }
        $why = if ($Matches[4]) { $Matches[4] } else { $comment }
        [pscustomobject]@{ Section = $section; Key = $Matches[1]; Value = $Matches[2]; Why = $why }
        $comment = ''
    }
}

function Get-Deviation([string]$root) {
    $root = (Resolve-Path $root).Path.TrimEnd('\', '/')
    $std = Join-Path $root 'standards'
    $proj = Get-ChildItem $root -Filter *.csproj | Select-Object -First 1
    $name = if ($proj) { $proj.BaseName } else { Split-Path $root -Leaf }
    $d = [ordered]@{ Name = $name; Root = $root; Pin = ''; Behind = @(); Edited = @(); Overrides = @()
        Unexplained = @(); Baseline = @(); BaselineGrew = 0; Suppressions = @(); Csproj = @(); Rules = @(); Ignore = @() }

    # ---- pin, how far behind the source, local edits to the vendored copy
    $vendorTxt = Join-Path $std 'VENDOR.txt'
    $repo = $null
    if (Test-Path $vendorTxt) {
        $v = @(Get-Content $vendorTxt)
        $repo = $v[0]; $d.Pin = $v[1]
    }
    # a URL pin is read from the clone vendor.ps1 keeps in the project's .scratch/vendor
    $tip = 'main'
    if ($repo -match '^[a-z]+://') {
        $repo = Join-Path $root '.scratch/vendor/standards'
        $tip = 'origin/main'
    }
    if ($repo -and (Test-Path (Join-Path $repo '.git'))) {
        $d.Behind = @(git -C $repo log --oneline "$($d.Pin)..$tip" 2>$null)
        $blobs = @{}
        foreach ($l in (git -C $repo ls-tree -r $d.Pin 2>$null)) {
            $parts = $l -split "`t"; $blobs[$parts[1]] = ($parts[0] -split ' ')[2]
        }
        $files = Get-ChildItem $std -Recurse -File | Where-Object { $_.Name -ne 'VENDOR.txt' }
        foreach ($f in $files) {
            $rel = $f.FullName.Substring($std.Length + 1).Replace('\', '/')
            $hash = git -C $repo hash-object --path=$rel $f.FullName
            if (-not $blobs.ContainsKey($rel)) { $d.Edited += "added $rel" }
            elseif ($blobs[$rel] -ne $hash) { $d.Edited += "changed $rel" }
            $blobs.Remove($rel)
        }
        foreach ($k in $blobs.Keys) { $d.Edited += "removed $k" }
    }

    # ---- the project's own .editorconfig block: overrides (each with a reason) and the frozen baseline
    $ecPath = Join-Path $root '.editorconfig'
    if (Test-Path $ecPath) {
        $block = Get-OwnBlock ([IO.File]::ReadAllText($ecPath))
        $d.Overrides = @(Get-Settings $block[0])
        $d.Unexplained = @($d.Overrides | Where-Object { -not $_.Why })
        $d.Baseline = @(Get-Settings $block[1])
        $headEc = git -C $root show HEAD:.editorconfig 2>$null
        $headVendor = git -C $root show HEAD:standards/VENDOR.txt 2>$null
        if ($headEc) {
            $before = @(Get-Settings (Get-OwnBlock ($headEc -join "`n"))[1]).Count
            $newRules = ($headVendor -join "`n").Trim() -ne ((Get-Content $vendorTxt -ErrorAction SilentlyContinue) -join "`n").Trim()
            if (-not $newRules) { $d.BaselineGrew = [Math]::Max(0, $d.Baseline.Count - $before) }
        }
    }

    # ---- suppressions in code, analyzer settings in csproj files, the project's own rules
    $skip = @('standards', '.godot', '.scratch', 'addons') + @($(if (Test-Path "$root/standards.json") {
        (Get-Content "$root/standards.json" -Raw | ConvertFrom-Json).ignore }))
    $d.Ignore = @($skip | Select-Object -Skip 4)
    $code = Get-ChildItem $root -Recurse -File -Filter *.cs | Where-Object {
        $rel = $_.FullName.Substring($root.Length + 1).Replace('\', '/')
        -not ($skip | Where-Object { $_ -and $rel.StartsWith("$($_.Trim('/'))/", 'OrdinalIgnoreCase') }) -and
            $rel -notmatch '(^|/)(bin|obj)/' }
    $d.Suppressions = @($code | Select-String '#pragma warning disable|SuppressMessage' | ForEach-Object {
        "$($_.Path.Substring($root.Length + 1).Replace('\', '/')):$($_.LineNumber)  $($_.Line.Trim())" })
    $d.Csproj = @(Get-ChildItem $root -Recurse -Filter *.csproj | Where-Object { $_.FullName -notmatch '[\\/](bin|obj|standards)[\\/]' } |
        Select-String '<(NoWarn|WarningsAsErrors|TreatWarningsAsErrors|AnalysisLevel|Nullable|WarningLevel)>' |
        ForEach-Object { "$($_.Filename): $($_.Line.Trim())" })
    $agents = Join-Path $root 'AGENTS.md'
    if (Test-Path $agents) {
        $d.Rules = @(Get-Content $agents | Where-Object { $_ -match '^## |^- \*\*' } |
            ForEach-Object { $_ -replace '^- \*\*([^*]+)\*\*.*', '  - $1' })
    }
    return [pscustomobject]$d
}

$all = @($Project | ForEach-Object { Get-Deviation $_ })
if ($PassThru) { return $all }

function Show-Brief($d) {
    $pin = if ($d.Pin) { $d.Pin.Substring(0, 8) } else { 'not vendored' }
    $behind = if ($d.Behind.Count) { ", $($d.Behind.Count) behind the source (re-vendor: ./vendor.ps1 standards -Ref main)" } else { '' }
    Write-Host "standards     $pin$behind"
    foreach ($e in $d.Edited) { Write-Host "standards     local edit: $e (edit the source, then re-vendor)" -ForegroundColor Yellow }
    $byRule = $d.Baseline | Group-Object Key | Sort-Object Count -Descending |
        ForEach-Object { "$($_.Name -replace 'dotnet_diagnostic\.|\.severity', '') $($_.Count)" }
    $files = @($d.Baseline | Select-Object -ExpandProperty Section -Unique).Count
    Write-Host "deviations    $($d.Overrides.Count) overrides, baseline $files files ($($byRule -join ', '))"
    foreach ($u in $d.Unexplained) { Write-Host "deviations    no reason: [$($u.Section)] $($u.Key) = $($u.Value)" -ForegroundColor Yellow }
    if ($d.BaselineGrew) { Write-Host "deviations    baseline grew by $($d.BaselineGrew) since HEAD" -ForegroundColor Yellow }
}

if ($Brief) { foreach ($d in $all) { Show-Brief $d }; return }

# ---- full markdown report
$md = [System.Collections.Generic.List[string]]::new()
$q = [string][char]96     # a markdown code quote; nested quotes in strings trip Windows PowerShell 5.1
function Or-None($items) { if (@($items).Count) { @($items) -join ', ' } else { 'none' } }
$md.Add("# Standard survey`n")
foreach ($d in $all) {
    $md.Add("## $($d.Name)`n")
    $md.Add("- **Pin:** $($d.Pin); $($d.Behind.Count) commits behind the source")
    foreach ($b in $d.Behind) { $md.Add("  - $b") }
    $md.Add('- **Local edits to the vendored standard:** ' + (Or-None $d.Edited))
    $md.Add("- **Overrides ($($d.Overrides.Count)):**")
    foreach ($o in $d.Overrides) {
        $why = $o.Why; if (-not $why) { $why = '**no reason given**' }
        $md.Add('  - ' + $q + "[$($o.Section)] $($o.Key) = $($o.Value)" + $q + ': ' + $why)
    }
    $byRule = $d.Baseline | Group-Object Key | Sort-Object Count -Descending
    $files = @($d.Baseline | Select-Object -ExpandProperty Section -Unique).Count
    $md.Add("- **Baseline:** $files files")
    foreach ($r in $byRule) { $md.Add('  - ' + ($r.Name -replace 'dotnet_diagnostic\.|\.severity', '') + ": $($r.Count) files") }
    $md.Add("- **Suppressions in code ($($d.Suppressions.Count)):**")
    foreach ($s in $d.Suppressions) { $md.Add('  - ' + $q + $s + $q) }
    $md.Add('- **Analyzer settings in csproj files:** ' + (Or-None ($d.Csproj | ForEach-Object { $q + $_ + $q })))
    $md.Add('- **Vendored folders skipped:** ' + (Or-None $d.Ignore))
    $md.Add('- **Project rules (AGENTS.md headings and bold leads; candidates to generalise):**')
    foreach ($r in $d.Rules) { $md.Add("  $r") }
    $md.Add('')
}

if ($all.Count -gt 1) {
    $md.Add("## Across projects`n")
    $shared = $all | ForEach-Object { $p = $_.Name; $_.Overrides | ForEach-Object { [pscustomobject]@{ P = $p; S = "[$($_.Section)] $($_.Key) = $($_.Value)" } } } |
        Group-Object S | Where-Object { @($_.Group.P | Select-Object -Unique).Count -gt 1 }
    $md.Add('- **The same override in several projects (candidate for the standard):**')
    if (-not $shared) { $md.Add('  - none') }
    foreach ($g in $shared) { $md.Add('  - ' + $q + $g.Name + $q + ' in ' + (Or-None ($g.Group.P | Select-Object -Unique))) }
    $md.Add('- **Rules under pressure (baselined files per rule, per project):**')
    $rules = $all | ForEach-Object { $_.Baseline } | Group-Object Key | Sort-Object Count -Descending
    foreach ($r in $rules) {
        $per = $all | ForEach-Object { $n = @($_.Baseline | Where-Object Key -eq $r.Name).Count; "$($_.Name) $n" }
        $md.Add("  - $($r.Name -replace 'dotnet_diagnostic\.|\.severity', ''): $($per -join ', ') files")
    }
}

$text = $md -join "`n"
if ($Out) { [IO.File]::WriteAllText($Out, $text + "`n"); Write-Host "survey written to $Out" } else { $text }
