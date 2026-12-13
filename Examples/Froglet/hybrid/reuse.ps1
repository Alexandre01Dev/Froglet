# Test a first measurement, the next build, explicit overrides and a changed program.
param([string]$Cli = "$PSScriptRoot/../../../Tools/FrogCli/bin/Debug/net10.0/frog.dll")
$ErrorActionPreference = 'Stop'
$Cli = (Resolve-Path $Cli).Path
if (!$env:FROGLET_HYBRID_FLETVM) { throw 'Set FROGLET_HYBRID_FLETVM to the FletVm binary.' }
$dir = [IO.Directory]::CreateTempSubdirectory('hybrid-check-').FullName
$source = Join-Path $dir 'kernel.flet'
Copy-Item "$PSScriptRoot/hot_loop.flet" $source
function Invoke-HybridExample([bool]$Measure, [string]$Answer, [string[]]$Options = @()) {
    $result = & dotnet $Cli run --native --hybrid @Options $source 2>&1 | Out-String
    if ($LASTEXITCODE -ne 0 -or !$result.Contains($Answer) -or $result.Contains('#frog-native-') -or
        $result.Contains('sumOfRemainders: stays C') -ne $Measure) { throw $result }
}
$settings = @{
    FROG_HOME = $dir
    FROGLET_HYBRID = 'on'
    FROGLET_HYBRID_VERBOSE = '1'
    FROGLET_HYBRID_REUSE = '1'
    FROGLET_HYBRID_MIN_NS = '500000000'
    FROGLET_HYBRID_PROFILE = $null
}
$old = @{}
try {
    foreach ($name in $settings.Keys) {
        $old[$name] = [Environment]::GetEnvironmentVariable($name)
        [Environment]::SetEnvironmentVariable($name, $settings[$name])
    }
    Invoke-HybridExample $true '8999820'
    Invoke-HybridExample $false '8999820'
    $files = @(Get-ChildItem "$dir/cache/hybrid/decisions/*.txt")
    if ($files.Count -ne 1 -or (Get-Content $files[0].FullName -Raw).Trim() -notmatch '^\d+$') {
        throw 'Expected one numeric decision'
    }
    $manual = Join-Path $dir 'manual.txt'
    Set-Content $manual '# froglet hybrid profile 2'
    Invoke-HybridExample $true '8999820' @('--hybrid-profile', $manual)
    $env:FROGLET_HYBRID_REUSE = '0'
    Invoke-HybridExample $true '8999820'
    $env:FROGLET_HYBRID_REUSE = '1'
    $env:FROGLET_HYBRID_MIN_NS = '400000000'
    Invoke-HybridExample $true '8999820'
    (Get-Content $source -Raw).Replace('round < 60', 'round < 30') | Set-Content $source
    Invoke-HybridExample $true '4499910'
    Invoke-HybridExample $false '4499910'
    $count = @(Get-ChildItem "$dir/cache/hybrid/decisions/*.txt").Count
    Add-Content $source 'panic("failed after measurement");'
    $failed = & dotnet $Cli run --native --hybrid $source 2>&1 | Out-String
    if ($LASTEXITCODE -eq 0 -or !$failed.Contains('failed after measurement') -or
        $failed.Contains('#frog-native-') -or @(Get-ChildItem "$dir/cache/hybrid/decisions/*.txt").Count -ne $count) {
        throw "Failed run must preserve diagnostics without adding decisions. $failed"
    }
    Write-Output "Hybrid feedback checks passed in $dir"
} finally {
    foreach ($name in $old.Keys) { [Environment]::SetEnvironmentVariable($name, $old[$name]) }
}
