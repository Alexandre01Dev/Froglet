# CCMEL's benchmark: the kernels of Tools/FrogletBenchmarks' suite compiled by CCMEL (Froglet compiling Froglet) and
# run by FletVm, the Froglet virtual machine compiled to native code, beside what the suite itself measures (the C#
# compiler's bytecode on the C# VM, its native C backend, C#, hand-written C). README.md says how to read it.
#
#   pwsh Tools/Ccmel/bench/run.ps1 -FletVm <fletvm.exe> -Ccmel <stage3.fletbc> [-Work H:\ccmel-bench] [-Runs 7]
#
# Every kernel gets the suite's iteration count, so its checksum must be the one the suite prints for C#. FletVm has no
# clock a program may read, so a pass is timed from outside: the median wall time of the process at that count, minus
# the median wall time of the same program at zero iterations (process start, file load, init).
param(
    [Parameter(Mandatory = $true)] [string] $FletVm,
    [Parameter(Mandatory = $true)] [string] $Ccmel,
    [string] $Work = "H:\ccmel-bench",
    [int] $Runs = 7,
    [string[]] $Kernel = @()
)
$ErrorActionPreference = "Stop"
$repo = (Resolve-Path "$PSScriptRoot\..\..\..").Path
$bench = Join-Path $repo "Tools\FrogletBenchmarks"

Add-Type -TypeDefinition @"
using System;
using System.Runtime.InteropServices;
public static class CcmelBenchMemory {
    [StructLayout(LayoutKind.Sequential)]
    struct Counters { public uint cb, PageFaultCount; public UIntPtr PeakWorkingSetSize, WorkingSetSize, a, b, c, d, PagefileUsage, PeakPagefileUsage; }
    [DllImport("kernel32.dll")] static extern bool K32GetProcessMemoryInfo(IntPtr process, out Counters counters, uint size);
    public static long Peak(IntPtr process) {
        Counters counters;
        return K32GetProcessMemoryInfo(process, out counters, (uint)Marshal.SizeOf(typeof(Counters))) ? (long)counters.PeakWorkingSetSize : -1;
    }
}
"@

function Invoke-Measured([string] $exe, [hashtable] $environment, [string] $directory) {
    $info = [System.Diagnostics.ProcessStartInfo]::new($exe)
    $info.UseShellExecute = $false
    $info.RedirectStandardOutput = $true
    $info.RedirectStandardError = $true
    $info.WorkingDirectory = $directory
    foreach ($key in $environment.Keys) { $info.Environment[$key] = $environment[$key] }
    $watch = [System.Diagnostics.Stopwatch]::StartNew()
    $process = [System.Diagnostics.Process]::Start($info)
    $errors = $process.StandardError.ReadToEndAsync()
    $output = $process.StandardOutput.ReadToEnd()
    $process.WaitForExit()
    $watch.Stop()
    $peak = [CcmelBenchMemory]::Peak($process.Handle)
    $cpu = $process.TotalProcessorTime.TotalSeconds
    $result = [pscustomobject]@{
        Seconds = $watch.Elapsed.TotalSeconds; Cpu = $cpu; Peak = $peak; Exit = $process.ExitCode
        Output = $output.Trim(); Errors = $errors.Result.Trim()
    }
    $process.Dispose()
    return $result
}

function Get-Median([double[]] $values) {
    $sorted = $values | Sort-Object
    $middle = [int][math]::Floor($sorted.Count / 2)
    if ($sorted.Count % 2 -eq 1) { return $sorted[$middle] }
    return ($sorted[$middle - 1] + $sorted[$middle]) / 2
}

# The suite's kernels, their iteration counts and sources: Suite/Kernels/<name>.flet, or for the seven kernels the
# suite took from RuntimeComparisonBenchmark, the C# constant that holds it.
$catalog = Get-Content (Join-Path $bench "Suite\KernelCatalog.cs")
$legacy = Get-Content -Raw (Join-Path $bench "RuntimeComparisonBenchmark.cs")
$legacyConstant = @{ integer = "FrogletSource"; allocation = "AllocationFrogletSource"; record = "RecordFrogletSource";
    state = "StateFrogletSource"; step = "StepFrogletSource"; list = "ListFrogletSource"; particles = "ParticlesFrogletSource" }
$kernels = [System.Collections.Generic.List[object]]::new()
$current = $null
foreach ($line in $catalog) {
    if ($line -match '^\s+"([a-z-]+)", \w+Aspect,') { $current = $Matches[1]; continue }
    if ($current -and ($line -match 'SuiteIterations:\s*([\d_]+)\)' -or $line -match '^\s+([\d_]+)\),\s*$')) {
        $kernels.Add([pscustomobject]@{ Name = $current; Iterations = [long]($Matches[1] -replace '_', '') })
        $current = $null
    }
}
# powershell -File passes "a,b" as one string: split it here. Copied out of $Kernel, which is $kernel to PowerShell:
# the loops below reuse that name, and the parameter's [string[]] type would turn each kernel into a string.
$only = @($Kernel | ForEach-Object { $_ -split ',' } | Where-Object { $_ })
Remove-Variable Kernel
if ($only.Count -gt 0) { $kernels = @($kernels | Where-Object { $only -contains $_.Name }) }

$programs = Join-Path $Work "programs"
New-Item -ItemType Directory -Force $programs | Out-Null
Copy-Item (Join-Path $repo "Tools\Ccmel\host-surface.txt") (Join-Path $Work "host-surface.txt") -Force
$workSlash = $Work.Replace('\', '/')

function Get-KernelSource($kernel) {
    if ($legacyConstant.ContainsKey($kernel.Name)) {
        $pattern = "internal const string $($legacyConstant[$kernel.Name]) = """"""\r?\n([\s\S]*?)\r?\n\s*"""""";"
        if ($legacy -notmatch $pattern) { throw "no source for $($kernel.Name)" }
        # A C# raw string: its closing quotes' indentation is taken off every line.
        return (($Matches[1] -split "\r?\n") | ForEach-Object { $_ -replace '^ {8}', '' }) -join "`n"
    }
    return Get-Content -Raw (Join-Path $bench "Suite\Kernels\$($kernel.Name).flet")
}

# 1. CCMEL compiles every program, on FletVm: each kernel at its count and at zero.
$results = @{}
foreach ($kernel in $kernels) {
    $body = Get-KernelSource $kernel
    $entry = [ordered]@{ Name = $kernel.Name; Iterations = $kernel.Iterations; Gap = $null; CompileSeconds = $null }
    foreach ($variant in @(@{ Suffix = ""; Count = $kernel.Iterations }, @{ Suffix = ".zero"; Count = 0 })) {
        $file = Join-Path $programs "$($kernel.Name)$($variant.Suffix).flet"
        $text = "Int iterationCount = $($variant.Count);`n$body`nprint(checksum);`n"
        [System.IO.File]::WriteAllText($file, $text, [System.Text.UTF8Encoding]::new($false))
        $fileSlash = $file.Replace('\', '/')
        $compiled = Invoke-Measured $FletVm @{
            FLETVM_FILE = $Ccmel; FLETVM_FS = $workSlash; FLETVM_ENV = "CCMEL_"; CCMEL_IN = $fileSlash
            CCMEL_OUT = [System.IO.Path]::ChangeExtension($fileSlash, ".ccmel.fletbc"); CCMEL_SURFACE = "$workSlash/host-surface.txt"
            CCMEL_CWD = "$workSlash/programs" } $programs
        if ($variant.Count -ne 0) { $entry.CompileSeconds = $compiled.Seconds; $entry.CompilePeak = $compiled.Peak }
        if ($compiled.Exit -ne 0 -or -not (Test-Path ([System.IO.Path]::ChangeExtension($file, ".ccmel.fletbc")))) {
            $entry.Gap = (($compiled.Output + "`n" + $compiled.Errors).Trim() -split "`n" | Where-Object { $_ -match 'error|FLET|ccmel' } | Select-Object -First 3) -join " / "
            if (-not $entry.Gap) { $entry.Gap = "exit $($compiled.Exit)" }
            break
        }
    }
    Write-Host ("* {0,-16} compiled by CCMEL in {1:N2} s{2}" -f $kernel.Name, $entry.CompileSeconds, $(if ($entry.Gap) { " - GAP: $($entry.Gap)" } else { "" }))
    $results[$kernel.Name] = $entry
}

# 2. The C# compiler and writer write the same programs (CcmelBenchBytecodeTests), to compare the bytes.
Write-Host "* the C# compiler writes the same programs"
$env:CCMEL_BENCH_DIR = $programs
& dotnet test (Join-Path $repo "Tests\Froglet.Tests\Froglet.Tests.csproj") -c Debug -nologo -v q `
    --filter "FullyQualifiedName~CcmelBenchBytecodeTests" | Select-String -Pattern "total|rreur|error" | ForEach-Object { Write-Host "  $_" }
Remove-Item Env:CCMEL_BENCH_DIR
foreach ($entry in $results.Values) {
    $same = $true
    foreach ($suffix in @("", ".zero")) {
        $ours = Join-Path $programs "$($entry.Name)$suffix.ccmel.fletbc"
        $theirs = Join-Path $programs "$($entry.Name)$suffix.csharp.fletbc"
        if (-not (Test-Path $ours) -or -not (Test-Path $theirs)) { $same = $null; break }
        $a = [System.IO.File]::ReadAllBytes($ours); $b = [System.IO.File]::ReadAllBytes($theirs)
        if ($a.Length -ne $b.Length) { $same = $false } else { for ($i = 0; $i -lt $a.Length; $i++) { if ($a[$i] -ne $b[$i]) { $same = $false; break } } }
    }
    $entry.Identical = $same
}

# 3. FletVm runs CCMEL's bytecode: at the count and at zero, alternating, $Runs times.
foreach ($entry in $results.Values | Sort-Object { $kernels.Name.IndexOf($_.Name) }) {
    if ($entry.Gap) { continue }
    $full = [System.Collections.Generic.List[double]]::new(); $zero = [System.Collections.Generic.List[double]]::new()
    $peaks = [System.Collections.Generic.List[double]]::new(); $checksums = @{}
    $cpuFull = [System.Collections.Generic.List[double]]::new(); $cpuZero = [System.Collections.Generic.List[double]]::new()
    for ($run = 0; $run -lt $Runs; $run++) {
        foreach ($suffix in @("", ".zero")) {
            $file = (Join-Path $programs "$($entry.Name)$suffix.ccmel.fletbc").Replace('\', '/')
            $ran = Invoke-Measured $FletVm @{ FLETVM_FILE = $file } $programs
            if ($ran.Exit -ne 0) { $entry.Failure = ($ran.Output + " " + $ran.Errors).Trim(); break }
            if ($suffix -eq "") { $full.Add($ran.Seconds); $cpuFull.Add($ran.Cpu); $peaks.Add($ran.Peak); $checksums[$ran.Output] = $true } else { $zero.Add($ran.Seconds); $cpuZero.Add($ran.Cpu) }
        }
        if ($entry.Failure) { break }
    }
    if ($entry.Failure) { Write-Host "* $($entry.Name): FAILED $($entry.Failure)"; continue }
    $entry.Wall = Get-Median $full
    $entry.Startup = Get-Median $zero
    $entry.Pass = [math]::Max([double]0, $entry.Wall - $entry.Startup)
    $entry.Peak = Get-Median $peaks
    $entry.CpuPass = [math]::Max([double]0, (Get-Median $cpuFull) - (Get-Median $cpuZero))
    $sortedFull = $full | Sort-Object
    $entry.WallMin = $sortedFull[0]; $entry.WallMax = $sortedFull[-1]
    $entry.Checksum = ($checksums.Keys -join " | ")
    Write-Host ("* {0,-16} FletVm {1:N4} s a pass (wall {2:N4} s, start {3:N4} s, cpu {6:N4} s), peak {4:N1} MB, checksum {5}" -f `
        $entry.Name, $entry.Pass, $entry.Wall, $entry.Startup, ($entry.Peak / 1MB), $entry.Checksum, $entry.CpuPass)
}

$json = Join-Path $Work "fletvm-results.json"
$results.Values | ForEach-Object { [pscustomobject]$_ } | ConvertTo-Json | Set-Content -Encoding utf8 $json
Write-Host "* results: $json"
