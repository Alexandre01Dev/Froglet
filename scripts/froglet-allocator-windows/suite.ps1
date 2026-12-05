# The benchmark suite's native column on each allocator, rounds alternating (Tools/FrogletBenchmarks/Reports/
# allocator-windows-2026-12-05.md). From the repository root, with MinGW gcc on the PATH:
#
#   powershell -ExecutionPolicy Bypass -File scripts\froglet-allocator-windows\suite.ps1 -Out C:\lf-build\alloc-out
#
# Writes suite-r<N>-<allocator>.md and its peak-memory log per pass; analyse.mjs compares them.
param([string]$Out, [int]$Rounds = 3, [string[]]$Allocators = @("malloc", "mimalloc"), [string]$Cc = "gcc")
$ErrorActionPreference = "Continue"
$root = (Resolve-Path (Join-Path $PSScriptRoot "..\..")).Path
New-Item -ItemType Directory -Force -Path $Out | Out-Null
Set-Location $root
dotnet build Tools/FrogletBenchmarks -c Release -m:2 -v q | Out-Null
for ($round = 1; $round -le $Rounds; $round++) {
    # The order rotates from round to round, so a machine that drifts weighs on every allocator alike.
    $order = 0..($Allocators.Count - 1) | ForEach-Object { $Allocators[($_ + $round - 1) % $Allocators.Count] }
    foreach ($alloc in $order) {
        $tag = "suite-r$round-$alloc"
        $env:FROGLET_BENCH_MALLOC = $alloc
        $env:FROGLET_BENCH_RSS_LOG = Join-Path $Out "$tag-rss.log"
        if (Test-Path $env:FROGLET_BENCH_RSS_LOG) { Remove-Item $env:FROGLET_BENCH_RSS_LOG }
        $start = Get-Date
        dotnet run -c Release --no-build --project Tools/FrogletBenchmarks -- --kernel all --cc $Cc --runs 3 --report (Join-Path $Out "$tag.md") *> (Join-Path $Out "$tag.log")
        "$tag exit $LASTEXITCODE $([int]((Get-Date) - $start).TotalSeconds) s" | Tee-Object -Append -FilePath (Join-Path $Out "progress.txt")
    }
}
Remove-Item Env:FROGLET_BENCH_MALLOC, Env:FROGLET_BENCH_RSS_LOG -ErrorAction SilentlyContinue
