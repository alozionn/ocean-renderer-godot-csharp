# Shared standard (D:/Programming/GameDev/architecture). Run from the project root after (re-)vendoring:
#   ./standards/tools/install.ps1              .editorconfig from the layers, tools/check.ps1, .gitignore, git hooks
#   ./standards/tools/install.ps1 -Baseline    also freeze today's ARCH findings, file by file (README: "Baseline")
# Safe to re-run: the project's own block at the end of .editorconfig is kept.
param([switch]$Baseline)
$ErrorActionPreference = 'Stop'
$s = Split-Path $PSScriptRoot -Parent          # the vendored standards folder
$root = Split-Path $s -Parent
Set-Location $root
$settings = if (Test-Path standards.json) { Get-Content standards.json -Raw | ConvertFrom-Json } else { [pscustomobject]@{} }
$isGodot = Test-Path project.godot

$marker = '# ==== project: this project''s own settings, kept by install.ps1. Every setting says why, on its line.'
$baselineMarker = '# ---- baseline: code that broke a rule when the rule arrived. Shrink it; check.ps1 -Strict fails if it grows.'

# ---- the project's own block (everything after the marker), split into overrides and baseline
$own = ''
if (Test-Path .editorconfig) {
    $old = [IO.File]::ReadAllText("$root/.editorconfig")
    $at = $old.IndexOf($marker)
    if ($at -ge 0) { $own = $old.Substring($at + $marker.Length).Trim("`r", "`n") }
}
$cut = $own.IndexOf($baselineMarker)
$overrides = if ($cut -ge 0) { $own.Substring(0, $cut).Trim("`r", "`n") } else { $own }
$frozen = if ($cut -ge 0) { $own.Substring($cut + $baselineMarker.Length).Trim("`r", "`n") } else { '' }

# ---- layers: csharp, then godot for Godot projects, then vendored folders the analyzers skip
$ec = [IO.File]::ReadAllText("$s/csharp/csharp.editorconfig").TrimEnd() + "`n"
if ($isGodot) { $ec += "`n" + [IO.File]::ReadAllText("$s/godot/godot.editorconfig").TrimEnd() + "`n" }
$ec += "`n# Vendored code: not ours to fix here (the standard itself and standards.json `"ignore`").`n"
foreach ($i in @('standards') + @($settings.ignore | Where-Object { $_ })) {
    # WHY: the compiler takes generated_code as "no nullable context" and warns (CS8669) at every string? in it
    $ec += "[$($i.Trim('/'))/**]`ngenerated_code = true`ndotnet_analyzer_diagnostic.severity = none`ndotnet_diagnostic.CS8669.severity = none`n"
}

function Write-EditorConfig([string]$frozenBlock) {
    $text = $ec + "`n$marker`n"
    if ($overrides) { $text += "$overrides`n" }
    if ($frozenBlock) { $text += "`n$baselineMarker`n$frozenBlock`n" }
    [IO.File]::WriteAllText("$root/.editorconfig", $text)
}

# ---- baseline: build without it, collect ARCH findings per file, write one section per file
if ($Baseline) {
    Write-EditorConfig ''
    $projects = @(Get-ChildItem *.csproj) + @(Get-ChildItem tests, tools -Recurse -Filter *.csproj -ErrorAction SilentlyContinue |
        Where-Object { $_.FullName -notmatch '[\\/](bin|obj)[\\/]' })
    $found = @{}
    foreach ($p in $projects) {
        $out = dotnet build $p.FullName -nologo -v q --no-incremental -p:StandardsStrict=false 2>&1
        foreach ($m in ($out | Select-String '^\s*(.+?\.cs)\(\d+,\d+\): (?:warning|error) (ARCH\d+)')) {
            $file = [IO.Path]::GetFullPath($m.Matches[0].Groups[1].Value)
            if (-not $file.StartsWith($root, 'OrdinalIgnoreCase')) { continue }
            $rel = $file.Substring($root.Length + 1).Replace('\', '/')
            if (-not $found[$rel]) { $found[$rel] = [System.Collections.Generic.SortedSet[string]]::new() }
            [void]$found[$rel].Add($m.Matches[0].Groups[2].Value)
        }
    }
    $frozen = ($found.Keys | Sort-Object | ForEach-Object {
        "[$_]`n" + (($found[$_] | ForEach-Object { "dotnet_diagnostic.$_.severity = suggestion" }) -join "`n")
    }) -join "`n"
    $pairs = ($found.Values | ForEach-Object { $_.Count } | Measure-Object -Sum).Sum
    Write-Host "baseline: $($found.Count) files, $pairs file-rule pairs"
}
Write-EditorConfig $frozen

# ---- the rest of the project wiring
Copy-Item "$s/tools/vendor.ps1" vendor.ps1 -Force
New-Item -ItemType Directory -Force tools | Out-Null
$shim = "# The project's one check: fix analyzer findings, build, test, report. See standards/general/AGENTS.md.`n" +
    "& `"`$PSScriptRoot/../standards/tools/check.ps1`" @args`nexit `$LASTEXITCODE`n"
[IO.File]::WriteAllText("$root/tools/check.ps1", $shim)

$gi = if (Test-Path .gitignore) { @(Get-Content .gitignore) } else { @() }
foreach ($line in '.scratch/', 'local.settings.json') { if ($gi -notcontains $line) { Add-Content .gitignore $line } }

if (Test-Path .git) {
    git config core.hooksPath standards/tools/hooks
    Write-Host 'git hooks: standards/tools/hooks'
}
Write-Host "standards installed (layers: general, csharp$(if ($isGodot) { ', godot' }))"
