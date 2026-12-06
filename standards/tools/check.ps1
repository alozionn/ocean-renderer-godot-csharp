# Shared standard (D:/Programming/GameDev/architecture); edit it there. Run through tools/check.ps1 from the project root.
#   tools/check.ps1            fix analyzer findings (dotnet format), build, test, report
#   tools/check.ps1 -Strict    warnings are errors, nothing is fixed, tours run, deviations must be explained
#   tools/check.ps1 -NoFix     don't fix, only check (what the git hook runs on branches)
param([switch]$Strict, [switch]$NoFix, [switch]$NoTours)
$ErrorActionPreference = 'Continue'
$root = Split-Path (Split-Path $PSScriptRoot -Parent) -Parent
Set-Location $root
$settings = if (Test-Path standards.json) { Get-Content standards.json -Raw | ConvertFrom-Json } else { [pscustomobject]@{} }
$ignore = @('.godot', '.git', '.scratch', 'addons', 'standards') + @($settings.ignore | Where-Object { $_ })
$failed = [System.Collections.Generic.List[string]]::new()

function Step([string]$name, [scriptblock]$body) {
    Write-Host "`n== $name" -ForegroundColor Cyan
    $global:LASTEXITCODE = 0
    & $body
    if ($LASTEXITCODE -ne 0) { $failed.Add($name); Write-Host "!! $name failed" -ForegroundColor Red }
}
function Rel([string]$p) { $p.Substring($root.Length + 1).Replace('\', '/') }
function Ignored([string]$rel) {
    foreach ($i in $ignore) { if ($rel.StartsWith($i.Trim('/') + '/', 'OrdinalIgnoreCase')) { return $true } }
    return ($rel -match '(^|/)(bin|obj)/')
}
$code = @(Get-ChildItem -Recurse -File -Filter *.cs | Where-Object { -not (Ignored (Rel $_.FullName)) })

# ---- fix what the analyzers flag (unused usings, redundant casts...). No whitespace reflow: code keeps its own shape.
$fixable = @(Get-ChildItem *.csproj) + @(Get-ChildItem tests, tools -Recurse -Filter *.csproj -ErrorAction SilentlyContinue)
if (-not $Strict -and -not $NoFix) { foreach ($p in $fixable) { Step "fix $(Rel $p.FullName)" { dotnet format style $p.FullName --severity warn -v q; dotnet format analyzers $p.FullName --severity warn -v q } } }

# ---- build
$projects = @(Get-ChildItem *.csproj) + @(Get-ChildItem tests, tools -Recurse -Filter *.csproj -ErrorAction SilentlyContinue |
    Where-Object { -not (Ignored (Rel $_.FullName)) })
$strictProp = if ($Strict) { '-p:StandardsStrict=true' } else { '-p:StandardsStrict=false' }
$script:warnings = 0
foreach ($p in $projects) {
    Step "build $(Rel $p.FullName)" {
        $out = dotnet build $p.FullName -nologo -v q --no-incremental $strictProp 2>&1
        $code_ = $LASTEXITCODE
        $out | Where-Object { $_ -match ': (error|warning) ' } | Sort-Object -Unique | ForEach-Object { Write-Host $_ }
        $m = $out | Select-String '(\d+) Warning\(s\)' | Select-Object -Last 1
        if ($m) { $script:warnings += [int]$m.Matches[0].Groups[1].Value }
        $global:LASTEXITCODE = $code_
    }
}

# ---- tests
if ($failed.Count -eq 0) {
    foreach ($t in Get-ChildItem tests -Recurse -Filter *.Tests.csproj -ErrorAction SilentlyContinue) {
        Step "tests $(Rel $t.FullName)" { dotnet run --project $t.FullName --no-build }
    }
}

# ---- tours (strict only): Godot from local.settings.json or $env:GODOT, always --fresh --slot 7
if ($Strict -and -not $NoTours -and $failed.Count -eq 0 -and $settings.tours) {
    $godot = $env:GODOT
    if (Test-Path local.settings.json) { $godot = (Get-Content local.settings.json -Raw | ConvertFrom-Json).godot }
    if (-not $godot -or -not (Test-Path $godot)) { $failed.Add('tours (no Godot: set "godot" in local.settings.json)') }
    else {
        foreach ($tour in $settings.tours) {
            Step "tour $tour" {
                $targs = @('--path', '.', '--') + ($tour -split ' ') + @('--fresh', '--slot', '7')
                $proc = Start-Process $godot -ArgumentList $targs -NoNewWindow -Wait -PassThru
                $global:LASTEXITCODE = $proc.ExitCode
            }
        }
    }
}

# ---- report (information only, never fails the check)
Write-Host "`n== report" -ForegroundColor Cyan
Write-Host "build warnings: $script:warnings$(if (-not $Strict -and $script:warnings) { ' (fine on a branch, not on main)' })"
$long = $code | ForEach-Object { [pscustomobject]@{ f = Rel $_.FullName; n = @(Get-Content $_.FullName).Count } } |
    Where-Object { $_.n -gt 500 } | Sort-Object n -Descending
foreach ($l in $long) { Write-Host ("long file     {0,5}  {1}" -f $l.n, $l.f) -ForegroundColor Yellow }
if (Test-Path game) {
    Get-ChildItem game -Recurse -Directory | Where-Object { -not (Ignored (Rel $_.FullName)) } | ForEach-Object {
        $n = @(Get-ChildItem $_.FullName -File | Where-Object { $_.Extension -notin '.uid', '.import' }).Count
        $sub = @(Get-ChildItem $_.FullName -Directory).Count
        if ($n -gt 0 -and $n -lt 3 -and $sub -eq 0) { Write-Host "small folder  $n files  $(Rel $_.FullName)" -ForegroundColor Yellow }
    }
}
$csproj = Get-ChildItem *.csproj | Select-Object -First 1
$pragmas = $code | Select-String '#pragma warning disable|SuppressMessage' | Where-Object { $_.Line -notmatch '//' }
foreach ($p in $pragmas) { Write-Host "unexplained suppression  $(Rel $p.Path):$($p.LineNumber)" -ForegroundColor Yellow }

# deviations from the standard (tools/survey.ps1): pin, local edits, overrides, baseline. On main they must be clean.
& "$PSScriptRoot/survey.ps1" -Project $root -Brief
$dev = & "$PSScriptRoot/survey.ps1" -Project $root -PassThru
if ($Strict) {
    if ($dev.Edited.Count) { $failed.Add('the vendored standard was edited in place (edit the source, re-vendor)') }
    if ($dev.Unexplained.Count) { $failed.Add('.editorconfig overrides without a reason') }
    if ($dev.BaselineGrew) { $failed.Add("the baseline grew by $($dev.BaselineGrew) (fix the new code instead)") }
    if ($pragmas) { $failed.Add('suppressions without a reason') }
}

# toolchain drift: installed versions vs the pins (general/AGENTS.md "Toolchain upgrades")
$dotnet = (dotnet --version) 2>$null
if (Test-Path global.json) {
    $pin = (Get-Content global.json -Raw | ConvertFrom-Json).sdk.version
    if ($pin -and $dotnet -and ($dotnet.Split('.')[0..1] -join '.') -ne ($pin.Split('.')[0..1] -join '.')) {
        Write-Host "toolchain: .NET $dotnet installed, global.json pins $pin -> upgrade steps in standards/general/AGENTS.md" -ForegroundColor Yellow
    }
}
if ($csproj -and (Test-Path local.settings.json)) {
    $godotExe = (Get-Content local.settings.json -Raw | ConvertFrom-Json).godot
    $sdk = ([xml](Get-Content $csproj.FullName)).Project.Sdk
    if ($godotExe -and (Test-Path $godotExe) -and $sdk -match '/(\d+\.\d+)') {
        $want = $Matches[1]
        $gv = (& $godotExe --version 2>$null | Select-Object -Last 1)
        if ($gv -and -not $gv.StartsWith($want)) {
            Write-Host "toolchain: Godot $gv in local.settings.json, csproj pins $sdk -> upgrade steps in standards/general/AGENTS.md" -ForegroundColor Yellow
        }
    }
}
if ($Strict -and $csproj) {
    $outdated = dotnet list $csproj.FullName package --outdated 2>$null | Select-String '^\s+>'
    foreach ($o in $outdated) { Write-Host "outdated package  $($o.Line.Trim())" -ForegroundColor Yellow }
}

if ($failed.Count) { Write-Host "`nFAILED: $($failed -join '; ')" -ForegroundColor Red; exit 1 }
Write-Host "`nOK$(if ($Strict) { ' (strict)' })" -ForegroundColor Green
exit 0
