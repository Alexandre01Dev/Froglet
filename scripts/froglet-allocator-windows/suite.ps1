# Run the matching historical job without resolving any managed tool in the native checkout.
if (-not $env:FROG_MANAGED_ROOT) { throw 'Set FROG_MANAGED_ROOT to a full recovery directory from scripts/recover-managed.sh.' }
Push-Location -LiteralPath $env:FROG_MANAGED_ROOT -ErrorAction Stop
try {
    if (-not (Test-Path -LiteralPath Froglet.sln)) { throw 'Expected a full managed recovery.' }
    & './scripts/froglet-allocator-windows/suite.ps1' @args
    exit $LASTEXITCODE
} finally { Pop-Location }
