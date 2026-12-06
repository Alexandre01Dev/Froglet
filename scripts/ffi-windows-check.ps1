# Windows checks for feat/ffi-ergonomics: extern blocks, handles, constants, CLong/CULong and UTF-8.
# Run from the root of a froglet checkout of the branch, in Windows PowerShell 5.1 or pwsh:
#   powershell -ExecutionPolicy Bypass -File scripts/ffi-windows-check.ps1
# It prints the toolchain it finds, runs the three suites, and lists every test with its outcome from the test
# results file (trx), not from the console, so neither the console's language nor its encoding matters. A
# skipped test prints its reason (no C compiler, no zlib, no sanitizers, ...): a skip is never read as a pass.

$ErrorActionPreference = 'Continue'
$env:DOTNET_CLI_UI_LANGUAGE = 'en'
$env:VSLANG = '1033'
$root = Get-Location
$log = Join-Path $root 'ffi-windows.log'
$results = Join-Path $root 'ffi-windows-results'
if (Test-Path $results) { Remove-Item -Recurse -Force $results }

Write-Host '== head'
git rev-parse HEAD

Write-Host '== toolchain (ForeignLibraryTests looks for clang, then gcc, then cc on PATH)'
foreach ($tool in 'clang', 'gcc', 'cc', 'cargo', 'rustc') {
    $found = Get-Command $tool -ErrorAction SilentlyContinue
    if ($found) { Write-Host "$tool -> $($found.Source)"; & $tool --version 2>&1 | Select-Object -First 1 }
    else { Write-Host "$tool -> not found" }
}
$gcc = Get-Command gcc -ErrorAction SilentlyContinue
if ($gcc) { Write-Host "gcc -dumpmachine -> $(& gcc -dumpmachine)" }
foreach ($dll in 'zlib1.dll', 'libsqlite3-0.dll', 'sqlite3.dll', 'libcurl-4.dll') {
    $where = (& where.exe $dll 2>$null | Select-Object -First 1)
    if ($where) { Write-Host "$dll -> $where" } else { Write-Host "$dll -> not on PATH" }
}

Write-Host '== tests (console log in ffi-windows.log)'
dotnet test Tests/Froglet.Tests `
    --filter 'FullyQualifiedName~ExternBlockTests|FullyQualifiedName~.ForeignLibraryTests|FullyQualifiedName~ExternFunctionTests' `
    --logger 'trx;LogFileName=ffi-windows.trx' --results-directory $results 2>&1 |
    Out-File -FilePath $log -Encoding utf8

$trx = Get-ChildItem -Path $results -Filter '*.trx' -Recurse | Select-Object -First 1
if (-not $trx) {
    Write-Host 'No test results file: the build or the test host failed. The end of the console log:'
    Get-Content -Path $log -Encoding utf8 | Select-Object -Last 60
    exit 1
}
[xml]$run = Get-Content -Path $trx.FullName -Encoding utf8 -Raw
$tests = @($run.TestRun.Results.UnitTestResult)

Write-Host '== outcome of each test'
$tests | Sort-Object outcome, testName | ForEach-Object { '{0,-12} {1}' -f $_.outcome, $_.testName }

Write-Host '== failures and skip reasons'
foreach ($test in $tests | Where-Object { $_.outcome -ne 'Passed' }) {
    Write-Host "--- $($test.outcome) $($test.testName)"
    $message = $test.Output.ErrorInfo.Message
    $stdout = $test.Output.StdOut
    foreach ($text in @($message, $stdout)) {
        if ($text) { ($text -split "`n" | Select-Object -First 30) -join "`n" | Write-Host }
    }
}

Write-Host '== totals'
# Counted from the results themselves: the trx summary leaves a skipped xUnit test out of notExecuted.
$byOutcome = $tests | Group-Object outcome
$count = { param($name) ($byOutcome | Where-Object Name -eq $name | Select-Object -ExpandProperty Count) + 0 }
Write-Host ("total {0}, passed {1}, failed {2}, skipped (NotExecuted) {3}" -f $tests.Count, (& $count 'Passed'),
    (& $count 'Failed'), (& $count 'NotExecuted'))
