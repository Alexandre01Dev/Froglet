# Run against a rebuilt self-hosted CLI, using a fresh, private object cache.
[CmdletBinding()]
param([string]$Frog = "$PSScriptRoot/../build/frog-stage2.exe")

$ErrorActionPreference = 'Stop'
$PSNativeCommandUseErrorActionPreference = $false
$Frog = (Resolve-Path -LiteralPath $Frog).Path
$sandbox = Join-Path ([IO.Path]::GetTempPath()) ("frog-ir-" + [guid]::NewGuid().ToString('N'))
$previous = $env:USERPROFILE, $env:FROG_CWD, $env:FROG_REPO_ROOT
$ext = if ($env:WINDIR) { '.exe' } else { '' }
$batch = if ($env:WINDIR) { 'build_step.cmd' } else { 'build_step.sh' }

function Invoke-CheckedBuild([string[]]$Options, [string]$Source = 'report.flet') {
    # The build cache (Cli/BuildCache.flet) emptied first: it would answer an unchanged build before the units are seen.
    Remove-Item -LiteralPath (Join-Path $sandbox '.frog/cache/selfhost-rt/builds') -Recurse -Force -ErrorAction SilentlyContinue
    $log = & $Frog build $Source @Options
    if ($LASTEXITCODE -ne 0) { throw "Build failed with $Options. $log" }
    return $log -join "`n"
}

function Assert-Reuse([string]$Expected, [string[]]$Options) {
    $log = Invoke-CheckedBuild (@('--native', '--entry', 'report', '--verbose', '-o', "sample$ext") + $Options)
    if ($log -notmatch "reused $Expected LLVM objects") { throw "Unexpected cache state. $log" }
}

function Assert-Report([int]$Expected) {
    & "./sample$ext" >stdout.txt 2>stderr.txt
    if ($LASTEXITCODE -ne 7 -or (Get-Content stdout.txt -Raw).Trim() -ne "$Expected" -or
        (Get-Content stderr.txt -Raw).Trim() -ne 'partial report') {
        throw 'Incorrect program output, stderr or exit status'
    }
}

[void](New-Item -ItemType Directory -Path $sandbox)
Push-Location $sandbox
try {
    $env:USERPROFILE = $sandbox
    $env:FROG_CWD = $sandbox
    $env:FROG_REPO_ROOT = (Resolve-Path "$PSScriptRoot/../../..").Path
    Copy-Item "$PSScriptRoot/../examples/report.flet" report.flet
    $work = Join-Path $sandbox '.frog/cache/selfhost-rt/work_report'
    Assert-Reuse '0 of 1' @('--dev')
    Assert-Reuse '1 of 1' @('--dev')
    Assert-Report 42
    Set-Content -LiteralPath "$work/module.o.key" -Value 'different compiler version'
    Assert-Reuse '0 of 1' @('--dev')
    Remove-Item -LiteralPath "$work/module.o"
    Assert-Reuse '0 of 1' @('--dev')
    Assert-Reuse '0 of 1' @('--release')

    # A failed link must not publish the new key, even though clang wrote an object.
    & $Frog build report.flet --native --dev --entry report -o "report.flet/blocked$ext" *> failure.log
    if ($LASTEXITCODE -eq 0 -or (Get-Item "$work/module.o.key").Length -ne 0) {
        throw 'Failed build left a reusable object'
    }
    Assert-Reuse '0 of 1' @('--dev')

    $split = @('--dev', '--chunks', '1')
    Assert-Reuse '0 of 5' $split
    Assert-Reuse '5 of 5' $split
    $source = (Get-Content report.flet -Raw).Replace('return 42;', 'return 99;')
    [IO.File]::WriteAllText("$sandbox/report.flet", $source)
    Assert-Reuse '[1-4] of 5' $split
    Assert-Report 99

    & $Frog run report.flet --entry report --dev >stdout.txt 2>stderr.txt
    if ($LASTEXITCODE -ne 7 -or (Get-Content stdout.txt -Raw).Trim() -ne '99' -or
        (Get-Content stderr.txt -Raw).Trim() -ne 'partial report') {
        throw 'frog run lost output or the nonzero exit status'
    }

    # A library needs an exported function: report.flet has none.
    [IO.File]::WriteAllText("$sandbox/answer.flet", "export fun answer(): Int {`n    return 42;`n}`n")
    $library = @('--lib', '--shared', '--dev', '-o', 'lib')
    [void](Invoke-CheckedBuild $library 'answer.flet')
    [void](Invoke-CheckedBuild $library 'answer.flet')
    if ((Get-Content "lib/.work/$batch" -Raw) -match 'Wno-override-module') {
        throw 'Library IR recompiled on a warm build'
    }
    & $Frog build report.flet --native --chunks 0 *> invalid.log
    if ($LASTEXITCODE -eq 0 -or (Get-Content invalid.log -Raw) -notmatch 'must be positive') {
        throw 'Expected a diagnostic for a zero-sized LLVM unit'
    }
    Write-Output 'Native object cache tests passed'
} finally {
    $env:USERPROFILE, $env:FROG_CWD, $env:FROG_REPO_ROOT = $previous
    Pop-Location
    Remove-Item -LiteralPath $sandbox -Recurse -Force
}
