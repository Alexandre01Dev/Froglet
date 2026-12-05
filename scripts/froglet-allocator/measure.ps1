# malloc against mimalloc for the native C backend, on this machine: speed and allocations per kernel, and memory
# at rest. Writes one Markdown report. Needs dotnet and a C compiler on the PATH (MinGW gcc or clang; `frog` does not
# drive MSVC). From the repository root:
#
#   powershell -ExecutionPolicy Bypass -File scripts\froglet-allocator\measure.ps1 -Cc gcc
#   powershell -ExecutionPolicy Bypass -File scripts\froglet-allocator\measure.ps1 -Cc clang -Out D:\lf-build\alloc-clang
#
# 1. The benchmark suite (`--kernel all`, its default warmups 3, repeats 7, runs 3), `-Rounds` times, alternating
#    malloc and mimalloc (FROGLET_BENCH_MALLOC=mimalloc links the native column and the hand-written C on mimalloc),
#    so drift on the machine falls on both. Per kernel: the median over rounds of the native column's median, and the
#    bytes, blocks and pool reuses one pass takes (the counted harness, FROGLET_TRACK_ALLOCATIONS).
# 2. scripts\froglet-memory-rest\measure.ps1: a small and a string-churning --lib, working set / private bytes after
#    one call, after a pause, and after <lib>_memory_trim.
#
# The same script runs on Linux under pwsh, for a report shaped alike.
param([string]$Cc = "gcc", [int]$Rounds = 3, [string]$Kernels = "all",
      [string]$Out = (Join-Path ([IO.Path]::GetTempPath()) "froglet-allocator"))
$ErrorActionPreference = "Stop"
$root = (Resolve-Path (Join-Path $PSScriptRoot "..\..")).Path
New-Item -ItemType Directory -Force -Path $Out | Out-Null
$report = Join-Path $Out "allocator-report.md"

Write-Host "Building FrogletBenchmarks..."
dotnet build (Join-Path $root "Tools\FrogletBenchmarks\FrogletBenchmarks.csproj") -c Release | Out-Null
if ($LASTEXITCODE -ne 0) { throw "Tools/FrogletBenchmarks did not build" }

function Median([double[]]$values) { $sorted = @($values | Sort-Object); return $sorted[[int][Math]::Floor($sorted.Count / 2)] }

$env:FROGLET_CC = $Cc
$runs = @{ malloc = @(); mimalloc = @() }
for ($round = 1; $round -le $Rounds; $round++) {
    foreach ($malloc in @("malloc", "mimalloc")) {
        if ($malloc -eq "mimalloc") { $env:FROGLET_BENCH_MALLOC = "mimalloc" } else { Remove-Item Env:FROGLET_BENCH_MALLOC -ErrorAction SilentlyContinue }
        $suite = Join-Path $Out "suite-$malloc-$round.md"
        Write-Host "Round $round, $malloc..."
        dotnet run --no-build -c Release --project (Join-Path $root "Tools\FrogletBenchmarks") -- --kernel $Kernels --report $suite |
            Out-File -Encoding utf8 (Join-Path $Out "suite-$malloc-$round.log")
        if ($LASTEXITCODE -ne 0) { throw "the suite failed ($malloc, round $round): see suite-$malloc-$round.log" }
        $runs[$malloc] += , (Import-Csv -Delimiter "`t" "$suite.tsv" | Where-Object { $_.column -eq "Froglet native C" })
    }
}
Remove-Item Env:FROGLET_BENCH_MALLOC -ErrorAction SilentlyContinue

$lines = @()
$lines += "# malloc against mimalloc, native C backend"
$lines += ""
$lines += "Machine: $([Environment]::OSVersion.VersionString), $([Environment]::ProcessorCount) logical processors; compiler: $((& $Cc --version | Select-Object -First 1))."
$lines += "Commit: $((git -C $root rev-parse --short HEAD)). Rounds: $Rounds, alternating. Times are the median over rounds of each run's median, in ms."
$lines += ""
$lines += "| kernel | malloc ms | mimalloc ms | mimalloc / malloc | bytes per pass (malloc / mimalloc) | blocks per pass | reused per pass |"
$lines += "|---|---|---|---|---|---|---|"
$ratios = @()
foreach ($row in $runs["malloc"][0]) {
    $name = $row.kernel
    $m = @($runs["malloc"] | ForEach-Object { $_ | Where-Object { $_.kernel -eq $name -and $_.state -eq "Measured" } | ForEach-Object { [double]::Parse($_.median_ms, [Globalization.CultureInfo]::InvariantCulture) } })
    $mi = @($runs["mimalloc"] | ForEach-Object { $_ | Where-Object { $_.kernel -eq $name -and $_.state -eq "Measured" } | ForEach-Object { [double]::Parse($_.median_ms, [Globalization.CultureInfo]::InvariantCulture) } })
    $other = $runs["mimalloc"][0] | Where-Object { $_.kernel -eq $name } | Select-Object -First 1
    if ($m.Count -eq 0 -or $mi.Count -eq 0) { $lines += "| $name | $($row.state) $($row.code) | $($other.state) $($other.code) | | | | |"; continue }
    $a = Median $m; $b = Median $mi; $ratio = $b / $a; $ratios += $ratio
    $lines += "| $name | {0:F3} | {1:F3} | {2:F2} | {3} / {4} | {5} / {6} | {7} / {8} |" -f $a, $b, $ratio, $row.bytes, $other.bytes, $row.blocks, $other.blocks, $row.reused, $other.reused
}
if ($ratios.Count -gt 0) {
    $geomean = [Math]::Exp((($ratios | ForEach-Object { [Math]::Log($_) }) | Measure-Object -Sum).Sum / $ratios.Count)
    $lines += ""
    $lines += "Geometric mean of mimalloc / malloc over $($ratios.Count) kernels: {0:F3}." -f $geomean
}

Write-Host "Memory at rest..."
$lines += ""
$lines += "## At rest (scripts/froglet-memory-rest)"
$lines += ""
$lines += '```'
$lines += (& (Get-Process -Id $PID).Path -ExecutionPolicy Bypass -File (Join-Path $root "scripts\froglet-memory-rest\measure.ps1") -Cc $Cc -Out (Join-Path $Out "rest") 2>&1 | Out-String).TrimEnd()
$lines += '```'
$lines | Out-File -Encoding utf8 $report
Write-Host "Report: $report"
