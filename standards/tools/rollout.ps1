# Takes the standard's current commit through every project in projects.json. README: "Changing the standard".
#   tools/rollout.ps1 -Branch chore/x [-Baseline] [-Message "..."]    vendor, install, strict check, commit on the branch
#   tools/rollout.ps1 -Branch chore/x -Merge                          merge the branch into main (strict hook)
#   tools/rollout.ps1 -Branch chore/x -Push                           push main where there is a remote
#   -Only ocean,sky limits it to projects whose folder has that name. One failing project doesn't stop the others.
param([Parameter(Mandatory)][string]$Branch, [string]$Message, [string[]]$Only, [switch]$Baseline, [switch]$Merge, [switch]$Push)
$ErrorActionPreference = 'Continue'
$source = Split-Path $PSScriptRoot -Parent
$commit = git -C $source rev-parse HEAD
$short = $commit.Substring(0, 8)
if (-not $Message) { $Message = "Standard ${short}: $(git -C $source log -1 --format=%s)" }
if (git -C $source status --porcelain) { throw 'the standard has uncommitted changes: commit them first' }
$projects = @((Get-Content "$source/projects.json" -Raw | ConvertFrom-Json).projects |
    Where-Object { -not $Only -or $Only -contains (Split-Path $_ -Leaf) })
$logs = Join-Path $source '.scratch/rollout'
New-Item -ItemType Directory -Force $logs | Out-Null
$ready = @()
$results = @()

# ---- one after the other: vendor.ps1 unpacks through a shared temp folder
foreach ($p in $projects) {
    $name = Split-Path $p -Leaf
    $on = git -C $p branch --show-current
    $dirty = git -C $p status --porcelain
    if ($Push) {
        if (-not (git -C $p remote)) { $results += "$name  no remote"; continue }
        git -C $p push --quiet origin main
        $results += "$name  $(if ($LASTEXITCODE) { 'PUSH FAILED' } else { 'pushed' })"
        continue
    }
    if ($dirty -and ($Merge -or $on -ne $Branch)) { $results += "$name  SKIPPED: uncommitted changes on $on"; continue }
    if ($Merge) {
        git -C $p switch --quiet main
        if ($LASTEXITCODE) { $results += "$name  SKIPPED: can't switch to main"; continue }
        $ready += $p
        continue
    }
    if ($on -ne $Branch) {
        if (git -C $p branch --list $Branch) { git -C $p switch --quiet $Branch } else { git -C $p switch --quiet -c $Branch }
        if ($LASTEXITCODE) { $results += "$name  SKIPPED: can't switch to $Branch"; continue }
    }
    # WHY: a project that pins the GitHub repo compares its copy with a cached clone, which has only what was pushed
    $repo = (Get-Content "$p/vendor.json" -Raw | ConvertFrom-Json).standards.repo
    if ($repo -match '^https?:') {
        $cache = Join-Path $p '.scratch/vendor/standards'
        if (-not (Test-Path "$cache/.git")) { git clone --quiet --no-checkout $repo $cache }
        git -C $cache fetch --quiet $source $commit
    }
    powershell -NoProfile -ExecutionPolicy Bypass -File "$p/vendor.ps1" standards -Ref $commit -From $source | Out-Null
    if ($LASTEXITCODE) { $results += "$name  VENDOR FAILED"; continue }
    $install = @('-NoProfile', '-ExecutionPolicy', 'Bypass', '-File', "$p/standards/tools/install.ps1") + @($(if ($Baseline) { '-Baseline' }))
    powershell @install | Select-String '^baseline' | ForEach-Object { Write-Host "$name  $_" }
    if ($LASTEXITCODE) { $results += "$name  INSTALL FAILED"; continue }
    $ready += $p
}

# ---- three at a time: strict check and commit, or merge
$work = {
    param($p, $branch, $message, $merge, $log)
    Set-Location $p
    if ($merge) { git merge --no-ff $branch -m "Merge $branch" 2>&1 | Out-File $log -Encoding utf8; return $LASTEXITCODE }
    powershell -NoProfile -ExecutionPolicy Bypass -File standards/tools/check.ps1 -Strict *>&1 | Out-File $log -Encoding utf8
    if ($LASTEXITCODE) { return $LASTEXITCODE }
    git add -A 2>&1 | Out-File $log -Encoding utf8 -Append
    git diff --cached --quiet
    if ($LASTEXITCODE -eq 0) { return 0 }
    git commit -m $message 2>&1 | Out-File $log -Encoding utf8 -Append
    return $LASTEXITCODE
}
$jobs = @()
foreach ($p in $ready) {
    while (@($jobs | Where-Object { $_.Job.State -eq 'Running' }).Count -ge 3) { Start-Sleep -Milliseconds 500 }
    $name = Split-Path $p -Leaf
    $log = Join-Path $logs "$name.log"
    $jobs += [pscustomobject]@{ Name = $name; Log = $log
        Job = Start-Job $work -ArgumentList $p, $Branch, $Message, $Merge.IsPresent, $log }
}
foreach ($j in $jobs) {
    $code = Receive-Job $j.Job -Wait -AutoRemoveJob | Select-Object -Last 1
    $results += "$($j.Name)  $(if ($code -eq 0) { 'OK' } else { "FAILED, see $($j.Log)" })"
}
Write-Host "`nstandard $short"
$results | ForEach-Object { Write-Host $_ -ForegroundColor $(if ($_ -cmatch 'FAILED|SKIPPED') { 'Red' } else { 'Green' }) }
if ($results -cmatch 'FAILED|SKIPPED') { exit 1 }
exit 0
