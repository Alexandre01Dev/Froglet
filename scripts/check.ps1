# froglet: bounded verification.
# The minute budget lives in scripts/check.sh; this file is only a launcher.
$ErrorActionPreference = 'Stop'
$bash = (Get-Command bash -ErrorAction SilentlyContinue)
if (-not $bash) {
  Write-Host "== check: bash not found (Git Bash required for time bounds)"
  exit 1
}
& $bash.Source (Join-Path $PSScriptRoot 'check.sh')
exit $LASTEXITCODE
