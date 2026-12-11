# Froglet Canon's tests (Tests/Froglet.Tests: CanonExampleTests and CanonTests) in named batches, one after the other.
#
# The whole set takes about 40 minutes on a loaded machine, one test process; each batch here is one `dotnet test`
# under about 10 minutes, with its own console log, trx file and duration, and a summary at the end.
#
#   powershell -ExecutionPolicy Bypass -File scripts/run-canon-tests.ps1                # build, then every batch
#   powershell -ExecutionPolicy Bypass -File scripts/run-canon-tests.ps1 -List          # the batches and what they hold
#   powershell -ExecutionPolicy Bypass -File scripts/run-canon-tests.ps1 -Batch i18n    # one batch (or -Batch i18n,data)
#   powershell -ExecutionPolicy Bypass -File scripts/run-canon-tests.ps1 -NoBuild       # the test project is built already
#
# A batch holds Canon modules: their README and doc-comment examples (CanonExampleTests, rows whose page is under
# Packages/canon/<module>/), their example folders (Examples/canon/<folder>) and the CanonTests facts that test them.
# The last batch, `rest`, runs whatever no other batch names (a package, folder or test added later), so the batches
# together always run the whole set. Packages/canon/TESTING.md lists the batches and their measured durations.
#
# frogsys (Packages/canon/sys/frogsys) is built by cargo once per test process; FROGLET_CANON_TARGET_DIR (set here to
# -CargoTargetDir) keeps cargo's output between batches, so only the first one pays for that build.

[CmdletBinding()]
param(
    [string[]] $Batch = @(),
    [switch] $List,
    [switch] $NoBuild,
    [string] $Configuration = 'Debug',
    [string] $LogDir = '',
    [string] $CargoTargetDir = '',
    [int] $BatchTimeoutMinutes = 11,
    [int] $BuildTimeoutMinutes = 11
)

$ErrorActionPreference = 'Stop'
$env:DOTNET_CLI_UI_LANGUAGE = 'en'
$env:VSLANG = '1033'
$env:DOTNET_CLI_TELEMETRY_OPTOUT = '1'

$root = Split-Path -Parent $PSScriptRoot
$project = Join-Path $root 'Tests/Froglet.Tests/Froglet.Tests.csproj'

# ------------------------------------------------------------------------------------------------ the batches

# Modules: package folders under Packages/canon (their pages) and folders under Examples/canon of the same name.
# Folders: other folders of Examples/canon. Tests: CanonTests methods. Facts: other test methods (full names).
$batches = [ordered]@{
    'text' = @{
        Modules = @('text', 'path', 'sys', 'all')
        Folders = @()
        Tests   = @('StringBuilderJoinsPiecesAndKeepsWhatItBuilt', 'IntegersReadAndWriteInEveryRadixWithTheWholeRange',
                    'StringViewScansBytesWithoutCopying', 'SplitJoinFormatPadAndCodecs',
                    'PathsJoinNormalizeAndSplitInBothStyles')
        Facts   = @('Froglet.Tests.CanonExampleTests.EveryCodeBlockOfCanonsDocumentationRuns',
                    'Froglet.Tests.CanonExampleTests.OnlyThePurePackagesOfferRun')
    }
    'fs-process' = @{
        Modules = @('fs', 'process', 'cli', 'log')
        Folders = @('lines')
        Tests   = @('WholeFilesReadAndWriteAndFailuresNameThePath', 'StreamsReadLinesWriteSeekAndCloseOnce',
                    'FoldersListWalkStatRenameCopyAndRemove', 'EnvironmentCurrentFolderAndClocks',
                    'ChildProcessesRunWithPipesAndExitCodes', 'ArgumentsComeFromTheHostOnTheVmAndFromArgvNatively',
                    'FloatsReadAndFormatAndStringsCompare', 'CommandLinesParseFlagsOptionsPositionalsAndSubCommands',
                    'LoggerWritesLevelledTextAndJsonLines', 'LoggerTakesFieldsAsAMapOnTheVmAndIl',
                    'ExitEndsTheProgramButNotTheHostOnTheVmAndIl')
        Facts   = @()
    }
    'test' = @{
        Modules = @('test')
        Folders = @()
        Tests   = @('SuiteRunsAssertionsAndSnapshotsOnEveryTier', 'DeepEqualityGenericListsAndCaughtRuntimeErrorsOnTheVmAndIl')
        Facts   = @()
    }
    'math-time' = @{
        Modules = @('math', 'time')
        Folders = @()
        Tests   = @('IntegerHelpersAndBigIntegersAgreeWithExactArithmetic',
                    'DecimalsParseRoundInEverySevenModesAndDivideAtAScale',
                    'TheGeneratorFollowsLEcuyersStreamAndTheSystemGivesRandomBytes', 'UuidsVersionFourAndSevenParseAndSort',
                    'SpansInstantsDatesAndOffsetsFollowIso8601')
        Facts   = @()
    }
    'i18n' = @{
        Modules = @('i18n')
        Folders = @()
        Tests   = @('PluralsNumbersListsDatesAndMessagesAgreeWithIcu')
        Facts   = @()
    }
    'data' = @{
        Modules = @('data', 'regex')
        Folders = @('csv-report')
        Tests   = @('JsonIsReadStrictlyAndWrittenBack', 'CsvFieldsQuoteSeparatorsAndLineBreaks', 'IniSectionsAndKeysRoundTrip',
                    'TomlReadsTheWholeSpecificationAndRefusesRedefinitions',
                    'XmlElementsEntitiesAndCdataNeverExpandDeclarations', 'PatternsMatchWithoutBacktrackingInLinearTime',
                    'FindAllIsLinearInTheNumberOfMatches')
        Facts   = @()
    }
    'crypto-compress' = @{
        Modules = @('crypto', 'compress')
        Folders = @()
        Tests   = @('WordOperationsWithoutBitOperatorsAndSha1FollowFips180',
                    'HashesMacsKeyDerivationAeadAndCurvesMatchPublishedVectors',
                    'DeflateZlibGzipAndZstdRoundTripAndReadOtherEncoders', 'ZipArchivesReadPythonsAndWriteWhatItReads')
        Facts   = @()
    }
    'image' = @{
        Modules = @('image')
        Folders = @()
        Tests   = @('PngReadsEveryColourTypeDepthAndInterlaceAndWritesWhatFfmpegReads',
                    'BaselineJpegDecodesWithinTwoLevelsOfFfmpeg')
        Facts   = @()
    }
    'net' = @{
        Modules = @('net', 'http', 'ws', 'concurrent', 'db')
        Folders = @()
        Tests   = @('AddressesParseAndPrintAndTcpAndUdpCarryBytesOnLoopback',
                    'MessagesUrlsAndTheClientFollowRfc9110And9112',
                    'TheServerRoutesKeepsConnectionsAliveAndRefusesBadRequests',
                    'WebSocketsHandshakeFrameAndCloseAsRfc6455Says',
                    'CombinatorsWaitForAllTheFirstWithinATimeAndABoundedNumber',
                    'SqliteBindsParametersRollsBackAndRefusesWritesWhenReadOnly',
                    'TlsHandshakesOnLoopbackRefuseBadCertificatesAndCarryHttps')
        Facts   = @()
    }
}

$examples = 'Froglet.Tests.CanonExampleTests'
$canonTests = 'Froglet.Tests.CanonTests'
$pageTest = "$examples.ADocumentedExample_PrintsItsOutputOnEveryTier"
$folderTest = "$examples.AnExampleFolder_PrintsItsExpectedFileOnEveryTier"

# A row of a theory is told apart by its display name: page: "Packages/canon/<module>/...", name: "<folder>".
function Get-BatchFilter($spec) {
    $clauses = @()
    foreach ($module in $spec.Modules) {
        $clauses += "(FullyQualifiedName=$pageTest&DisplayName~Packages/canon/$module/)"
        $clauses += "(FullyQualifiedName=$folderTest&DisplayName~`"$module`")"
    }
    foreach ($folder in $spec.Folders) {
        $clauses += "(FullyQualifiedName=$folderTest&DisplayName~`"$folder`")"
    }
    foreach ($test in $spec.Tests) { $clauses += "FullyQualifiedName=$canonTests.$test" }
    foreach ($fact in $spec.Facts) { $clauses += "FullyQualifiedName=$fact" }
    return ($clauses -join '|')
}

# Everything of the two classes that no batch names.
function Get-RestFilter {
    $not = @()
    foreach ($spec in $batches.Values) {
        foreach ($module in $spec.Modules) {
            $not += "DisplayName!~Packages/canon/$module/"
            $not += "DisplayName!~`"$module`""
        }
        foreach ($folder in $spec.Folders) { $not += "DisplayName!~`"$folder`"" }
        foreach ($test in $spec.Tests) { $not += "FullyQualifiedName!=$canonTests.$test" }
        foreach ($fact in $spec.Facts) { $not += "FullyQualifiedName!=$fact" }
    }
    return "(FullyQualifiedName~$examples.|FullyQualifiedName~$canonTests.)&" + ($not -join '&')
}

$batches['rest'] = @{ Modules = @(); Folders = @(); Tests = @(); Facts = @(); Rest = $true }

function Get-Filter($name) {
    $spec = $batches[$name]
    if ($spec.ContainsKey('Rest')) { return Get-RestFilter }
    return Get-BatchFilter $spec
}

# The packages and example folders no batch names (they run in `rest`).
function Get-Unassigned {
    $named = @{}
    foreach ($spec in $batches.Values) {
        foreach ($m in $spec.Modules) { $named[$m] = $true }
        foreach ($f in $spec.Folders) { $named[$f] = $true }
    }
    $all = @(Get-ChildItem -Directory (Join-Path $root 'Packages/canon')) + @(Get-ChildItem -Directory (Join-Path $root 'Examples/canon'))
    return @($all | ForEach-Object { $_.Name } | Sort-Object -Unique | Where-Object { -not $named.ContainsKey($_) })
}

if ($List) {
    foreach ($name in $batches.Keys) {
        $spec = $batches[$name]
        if ($spec.ContainsKey('Rest')) {
            $left = Get-Unassigned
            $what = if ($left.Count -gt 0) { 'unassigned: ' + ($left -join ', ') } else { 'nothing today (anything added later)' }
            Write-Host ('{0,-16} {1}' -f $name, $what)
            continue
        }
        $parts = @()
        if ($spec.Modules.Count -gt 0) { $parts += 'modules ' + ($spec.Modules -join ', ') }
        if ($spec.Folders.Count -gt 0) { $parts += 'folders ' + ($spec.Folders -join ', ') }
        $parts += "$($spec.Tests.Count + $spec.Facts.Count) facts"
        Write-Host ('{0,-16} {1}' -f $name, ($parts -join '; '))
    }
    exit 0
}

$selected = @()
if ($Batch.Count -eq 0) {
    $selected = @($batches.Keys)
} else {
    foreach ($b in ($Batch | ForEach-Object { $_ -split ',' } | Where-Object { $_ })) {
        if (-not $batches.Contains($b)) {
            Write-Host "No batch '$b'. The batches: $(@($batches.Keys) -join ', ')."
            exit 2
        }
        $selected += $b
    }
}

# --------------------------------------------------------------------------------------------------- the run

$stamp = Get-Date -Format 'yyyyMMdd-HHmmss'
if (-not $LogDir) { $LogDir = Join-Path $root "TestResults/canon-batches/$stamp" }
New-Item -ItemType Directory -Force -Path $LogDir | Out-Null
if (-not $CargoTargetDir) {
    $CargoTargetDir = if ($env:FROGLET_CANON_TARGET_DIR) { $env:FROGLET_CANON_TARGET_DIR } else { Join-Path $root 'TestResults/canon-cargo-target' }
}
New-Item -ItemType Directory -Force -Path $CargoTargetDir | Out-Null
$env:FROGLET_CANON_TARGET_DIR = $CargoTargetDir

# Runs dotnet with an argument line (written as the C runtime reads it), its output in a log; kills the process tree
# (by its id) past the timeout. Returns the exit code, or $null after a timeout.
function Invoke-Bounded([string] $arguments, [string] $log, [int] $minutes) {
    $process = Start-Process -FilePath 'dotnet' -ArgumentList $arguments -WorkingDirectory $root -NoNewWindow -PassThru `
        -RedirectStandardOutput $log -RedirectStandardError "$log.err"
    $null = $process.Handle   # keeps the exit code readable once it ends
    if (-not $process.WaitForExit($minutes * 60 * 1000)) {
        & taskkill.exe /T /F /PID $process.Id | Out-Null
        return $null
    }
    $process.WaitForExit()
    return $process.ExitCode
}

function Format-Duration([TimeSpan] $span) { return '{0}:{1:00}' -f [int][Math]::Floor($span.TotalMinutes), $span.Seconds }

Write-Host "Logs in $LogDir; cargo's output for frogsys in $CargoTargetDir."
if (-not $NoBuild) {
    $log = Join-Path $LogDir 'build.log'
    Write-Host "== build ($Configuration, -m:1)"
    $watch = [Diagnostics.Stopwatch]::StartNew()
    $code = Invoke-Bounded "build `"$project`" -c $Configuration -m:1 -nologo" $log $BuildTimeoutMinutes
    Write-Host "   $(Format-Duration $watch.Elapsed), exit $code"
    if ($code -ne 0) {
        Write-Host '   The build failed or ran out of time; the end of its log:'
        Get-Content $log -Tail 30 | ForEach-Object { Write-Host "   $_" }
        exit 1
    }
}

$summary = @()
foreach ($name in $selected) {
    $filter = Get-Filter $name
    $log = Join-Path $LogDir "$name.log"
    Set-Content -Path (Join-Path $LogDir "$name.filter.txt") -Value $filter -Encoding utf8
    Write-Host "== $name"
    # dotnet test hands the filter to MSBuild as a property, where a quote would end the value: %22 is MSBuild's
    # escape for it, undone before the filter reaches the test platform.
    $escaped = $filter.Replace('"', '%22')
    $arguments = "test `"$project`" -c $Configuration --no-build -m:1 --filter `"$escaped`" " +
        "--logger `"trx;LogFileName=$name.trx`" --logger `"console;verbosity=normal`" --results-directory `"$LogDir`""
    $watch = [Diagnostics.Stopwatch]::StartNew()
    $code = Invoke-Bounded $arguments $log $BatchTimeoutMinutes
    $elapsed = $watch.Elapsed
    $row = [ordered]@{ Batch = $name; Duration = Format-Duration $elapsed; Total = 0; Passed = 0; Failed = 0; Skipped = 0; Outcome = '' }
    $trx = Join-Path $LogDir "$name.trx"
    $failedNames = @()
    if (Test-Path $trx) {
        [xml] $results = Get-Content -Raw -Encoding utf8 $trx
        $counters = $results.TestRun.ResultSummary.Counters
        $row.Total = [int] $counters.total
        $row.Passed = [int] $counters.passed
        $row.Failed = [int] $counters.failed
        $row.Skipped = [int] $counters.total - [int] $counters.executed
        $failedNames = @($results.TestRun.Results.UnitTestResult | Where-Object { $_.outcome -eq 'Failed' } | ForEach-Object { $_.testName })
    }
    $row.Outcome = if ($null -eq $code) { "timeout ($BatchTimeoutMinutes min)" }
        elseif (-not (Test-Path $trx)) { if ($code -eq 0) { 'no tests' } else { "no results (exit $code)" } }
        elseif ($row.Failed -gt 0) { 'failed' } else { 'passed' }
    Write-Host ("   {0}: {1} passed, {2} failed, {3} not run, of {4}, in {5}" -f $row.Outcome, $row.Passed, $row.Failed, $row.Skipped, $row.Total, $row.Duration)
    foreach ($failed in $failedNames) { Write-Host "   FAIL $failed" }
    $summary += [pscustomobject] $row
}

Write-Host ''
Write-Host '== summary'
$table = $summary | Format-Table -AutoSize | Out-String
Write-Host $table
$table | Set-Content -Path (Join-Path $LogDir 'summary.txt') -Encoding utf8
$bad = @($summary | Where-Object { $_.Outcome -ne 'passed' -and $_.Outcome -ne 'no tests' })
if ($bad.Count -gt 0) { exit 1 }
exit 0
