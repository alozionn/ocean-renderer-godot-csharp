# Takes the standard's current commit through every project in projects.json. README: "Changing the standard".
#   tools/rollout.ps1 -Branch chore/x [-Baseline] [-Message "..."]    vendor, install, strict check, commit on the branch
#   tools/rollout.ps1 -Branch chore/x -Continue                       the same, after fixing a project that failed
#   tools/rollout.ps1 -Branch chore/x -Merge                          merge the branch into main (strict hook)
#   tools/rollout.ps1 -Branch chore/x -Push                           push main where there is a remote
#   -Only ocean,sky limits it to projects whose folder has that name. One failing project doesn't stop the others.
param([Parameter(Mandatory)][string]$Branch, [string]$Message, [string[]]$Only,
    [switch]$Baseline, [switch]$Continue, [switch]$Merge, [switch]$Push)
$ErrorActionPreference = 'Continue'
if ($Merge -and $Push) { throw '-Merge and -Push are separate runs' }
if ($Branch -in 'main', 'master') { throw 'the branch is where the change waits, not main' }
$source = Split-Path $PSScriptRoot -Parent
if (git -C $source status --porcelain) { throw 'the standard has uncommitted changes: commit them first' }
$commit = git -C $source rev-parse HEAD
$short = $commit.Substring(0, 8)
if (-not $Message) { $Message = "Standard ${short}: $(git -C $source log -1 --format=%s)" }

$projects = @((Get-Content "$source/projects.json" -Raw | ConvertFrom-Json).projects)
$Only = @($Only -split ',' | Where-Object { $_ })     # powershell -File passes "a,b" as one string
$names = @($projects | ForEach-Object { Split-Path $_ -Leaf })
$unknown = @($Only | Where-Object { $names -notcontains $_ })
if ($unknown) { throw "not in projects.json: $($unknown -join ', ')" }
if ($Only) { $projects = @($projects | Where-Object { $Only -contains (Split-Path $_ -Leaf) }) }
$logs = Join-Path $source '.scratch/rollout'
New-Item -ItemType Directory -Force $logs | Out-Null

# Each step below returns '' when it went well, else what went wrong.

function Get-Pin($p) { @(git -C $p show "refs/heads/${Branch}:standards/VENDOR.txt" 2>$null)[1] }

function Test-Branch($p) {
    git -C $p rev-parse --verify --quiet "refs/heads/$Branch" | Out-Null
    if ($LASTEXITCODE) { return "SKIPPED: no branch $Branch" }
    # the branch's copy must be this standard; a merge commit in the standard changes the id, not the files
    $pin = Get-Pin $p
    if ($pin) { git -C $source diff --quiet $pin $commit }
    if (-not $pin -or $LASTEXITCODE) { return "SKIPPED: $Branch does not have standard $short; roll out first" }
    return ''
}

function Send-Main($p) {
    if (-not (git -C $p remote)) { return 'no remote' }
    $problem = Test-Branch $p
    if ($problem) { return $problem }
    git -C $p merge-base --is-ancestor "refs/heads/$Branch" refs/heads/main
    if ($LASTEXITCODE) { return "SKIPPED: $Branch is not merged into main" }
    git -C $source merge-base --is-ancestor (Get-Pin $p) refs/remotes/origin/main
    if ($LASTEXITCODE) { return 'SKIPPED: the standard commit it pins is not on GitHub; roll out again' }
    git -C $p push --quiet origin main
    if ($LASTEXITCODE) { return 'PUSH FAILED' }
    return 'pushed'
}

function Enter-Branch($p) {
    $on = git -C $p branch --show-current
    if (git -C $p status --porcelain) {
        if ($on -ne $Branch) { return "SKIPPED: uncommitted changes on $on" }
        if (-not $Continue) { return 'SKIPPED: uncommitted changes; -Continue commits them with the rollout' }
        return Test-VendoredCopy $p
    }
    if ($on -eq $Branch) { return '' }
    git -C $p rev-parse --verify --quiet "refs/heads/$Branch" | Out-Null
    if ($LASTEXITCODE) { git -C $p switch --quiet -c $Branch main } else { git -C $p switch --quiet $Branch }
    if ($LASTEXITCODE) { return "SKIPPED: can't switch to $Branch" }
    return ''
}

# Vendoring replaces standards/, so a fix made in there would be lost: it belongs in the standard.
function Test-VendoredCopy($p) {
    $pin = @(Get-Content "$p/standards/VENDOR.txt" -ErrorAction SilentlyContinue)[1]
    if (-not $pin) { return 'SKIPPED: standards/VENDOR.txt is missing; restore standards/ from git' }
    $env:GIT_INDEX_FILE = Join-Path $logs 'index'
    try {
        git -C $source read-tree $pin
        if ($LASTEXITCODE) { return "SKIPPED: the standard has no commit $pin" }
        $edited = @(git "--git-dir=$source/.git" "--work-tree=$p/standards" -C "$p/standards" status --porcelain |
            Where-Object { $_[1] -ne ' ' -and $_ -notmatch 'VENDOR\.txt$' })    # column 2: files against the pin
    }
    finally { Remove-Item Env:GIT_INDEX_FILE; Remove-Item (Join-Path $logs 'index') -ErrorAction SilentlyContinue }
    if ($edited) { return "SKIPPED: standards/ was edited here, make the change in the standard: $($edited -join '; ')" }
    return ''
}

function Update-Standard($p) {
    # a project that pins the GitHub repo compares its copy with a cached clone, which has only what was pushed
    $repo = (Get-Content "$p/vendor.json" -Raw | ConvertFrom-Json).standards.repo
    if ($repo -match '^https?:') {
        $cache = Join-Path $p '.scratch/vendor/standards'
        if (-not (Test-Path "$cache/.git")) { git clone --quiet --no-checkout $repo $cache }
        git -C $cache fetch --quiet $source $commit
        if ($LASTEXITCODE) { return 'VENDOR FAILED: no cached clone of the standard' }
    }
    powershell -NoProfile -ExecutionPolicy Bypass -File "$p/vendor.ps1" standards -Ref $commit -From $source | Out-Null
    if ($LASTEXITCODE) { return 'VENDOR FAILED' }
    $install = @('-NoProfile', '-ExecutionPolicy', 'Bypass', '-File', "$p/standards/tools/install.ps1")
    if ($Baseline) { $install += '-Baseline' }
    $said = powershell @install
    if ($LASTEXITCODE) { return 'INSTALL FAILED' }
    $said | Select-String '^baseline' | ForEach-Object { Write-Host "$(Split-Path $p -Leaf)  $_" }
    return ''
}

function Enter-Main($p) {
    if (git -C $p status --porcelain) { return "SKIPPED: uncommitted changes on $(git -C $p branch --show-current)" }
    $problem = Test-Branch $p
    if ($problem) { return $problem }
    git -C $p switch --quiet main
    if ($LASTEXITCODE) { return "SKIPPED: can't switch to main" }
    return ''
}

# ---- one after the other: vendor.ps1 unpacks through a shared temp folder
if ($Push) {
    git -C $source merge-base --is-ancestor $commit refs/remotes/origin/main
    if ($LASTEXITCODE) { throw "push the standard first: origin/main does not have $short" }
}
$ready = @()
$results = @()
foreach ($p in $projects) {
    $name = Split-Path $p -Leaf
    if ($Push) { $results += "$name  $(Send-Main $p)"; continue }
    if ($Merge) { $problem = Enter-Main $p }
    else {
        $problem = Enter-Branch $p
        if (-not $problem) { $problem = Update-Standard $p }
    }
    if ($problem) { $results += "$name  $problem" } else { $ready += $p }
}

# ---- three at a time: strict check and commit, or merge
$work = {
    param($p, $branch, $message, $merge, $log)
    Set-Location -LiteralPath $p
    if ($merge) {
        git merge --no-ff "refs/heads/$branch" -m "Merge $branch" 2>&1 | Out-File $log -Encoding utf8
        $code = $LASTEXITCODE
        if ($code) {
            git merge --abort 2>&1 | Out-File $log -Encoding utf8 -Append
            git switch --quiet $branch 2>&1 | Out-File $log -Encoding utf8 -Append
            if ($LASTEXITCODE) { return 'undo' }
        }
        return $code
    }
    powershell -NoProfile -ExecutionPolicy Bypass -File standards/tools/check.ps1 -Strict *>&1 | Out-File $log -Encoding utf8
    if ($LASTEXITCODE) { return $LASTEXITCODE }
    git add -A 2>&1 | Out-File $log -Encoding utf8 -Append
    if ($LASTEXITCODE) { return $LASTEXITCODE }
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
    $state = switch ($code) { 0 { 'OK' } 'undo' { "MERGE FAILED and could not be undone, see $($j.Log)" } default { "FAILED, see $($j.Log)" } }
    $results += "$($j.Name)  $state"
}
Write-Host "`nstandard $short"
$results | ForEach-Object { Write-Host $_ -ForegroundColor $(if ($_ -cmatch 'FAILED|SKIPPED') { 'Red' } else { 'Green' }) }
if ($results -cmatch 'FAILED|SKIPPED') { exit 1 }
exit 0
