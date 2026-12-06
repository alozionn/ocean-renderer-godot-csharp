# The project's one check: fix analyzer findings, build, test, report. See standards/general/AGENTS.md.
& "$PSScriptRoot/../standards/tools/check.ps1" @args
exit $LASTEXITCODE
