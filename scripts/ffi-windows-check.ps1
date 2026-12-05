# Windows checks for feat/ffi-ergonomics: extern blocks, handles, constants, CLong/CULong and UTF-8.
# Run from the root of a froglet checkout of the branch:  pwsh -File scripts/ffi-windows-check.ps1
# It prints the toolchain it finds, runs the three suites, and lists every test of interest with its outcome:
# a skipped test says why (no C compiler, no zlib, ...), so a skip is never read as a pass.

$ErrorActionPreference = 'Continue'
$log = Join-Path (Get-Location) 'ffi-windows.log'

Write-Host "== head"
git rev-parse HEAD

Write-Host "== toolchain (ForeignLibraryTests looks for clang, then gcc, then cc on PATH)"
foreach ($tool in 'clang', 'gcc', 'cc') {
    $found = Get-Command $tool -ErrorAction SilentlyContinue
    if ($found) { Write-Host "$tool -> $($found.Source)"; & $tool --version 2>&1 | Select-Object -First 2 }
    else { Write-Host "$tool -> not found" }
}

Write-Host "== tests"
dotnet test Tests/Froglet.Tests `
    --filter "FullyQualifiedName~ExternBlockTests|FullyQualifiedName~.ForeignLibraryTests|FullyQualifiedName~ExternFunctionTests" `
    --logger "console;verbosity=normal" 2>&1 | Tee-Object -FilePath $log | Out-Null

Write-Host "== outcome of each test"
Select-String -Path $log -Pattern '^\s+(Passed|Failed|Skipped) Froglet\.' | ForEach-Object { $_.Line.Trim() }

Write-Host "== failures and skip reasons (full text in $log)"
Select-String -Path $log -Pattern '^\s+(Failed|Skipped) Froglet\.' -Context 0, 12 | ForEach-Object {
    $_.Line.Trim(); $_.Context.PostContext | Select-Object -First 12
}

Write-Host "== totals"
Select-String -Path $log -Pattern '(Passed|Failed)!\s+-' | ForEach-Object { $_.Line.Trim() }
