# A Froglet --lib at rest on malloc, malloc in a Segment Heap process and mimalloc, the builds' order rotating run
# by run (Tools/FrogletBenchmarks/Reports/allocator-windows-2026-12-05.md). Windows, MinGW gcc and windres on the PATH:
#
#   powershell -ExecutionPolicy Bypass -File scripts\froglet-allocator-windows\rest.ps1 -Out C:\lf-build\alloc-out\rest
#
# Libraries and host: scripts/froglet-memory-rest. Scenarios: "small" (the runtime alone), "page" (200 000 strings
# built and dropped, once), "page-x20" (the same call 20 times: a long-running host). Prints medians, KiB, working set /
# private bytes, at each step, the peak, and the time per call.
param([string]$Out, [int]$Runs = 7)
$ErrorActionPreference = "Stop"
$repo = (Resolve-Path (Join-Path $PSScriptRoot "..\..")).Path
$here = Join-Path $repo "scripts\froglet-memory-rest"
$out = $Out
New-Item -ItemType Directory -Force -Path $out | Out-Null
dotnet build (Join-Path $repo "Tools\FrogCli\FrogCli.csproj") -c Release -o (Join-Path $out "frog") | Out-Null
if ($LASTEXITCODE -ne 0) { throw "Tools/FrogCli did not build" }
$frog = Join-Path $out "frog\frog.exe"

function Median([double[]]$values) { $s = @($values | Sort-Object); if ($s.Count % 2) { $s[[int][Math]::Floor($s.Count / 2)] } else { ($s[$s.Count / 2 - 1] + $s[$s.Count / 2]) / 2 } }

$scenarios = @(
    @{ name = "small";      lib = "small"; call = "small_hello"; work = 1;      calls = 1 },
    @{ name = "page";       lib = "page";  call = "page_load";   work = 200000; calls = 1 },
    @{ name = "page-x20";   lib = "page";  call = "page_load";   work = 200000; calls = 20 }
)
$libs = @{}
foreach ($lib in @("small", "page")) {
    foreach ($malloc in @("system", "mimalloc")) {
        $dir = Join-Path $out "$lib-$malloc"
        if (Test-Path $dir) { Remove-Item -Recurse -Force $dir }
        & $frog build --lib (Join-Path $here "$lib.flet") --static --cc gcc --malloc $malloc -o $dir | Out-Null
        if ($LASTEXITCODE -ne 0) { throw "frog build --lib $lib --malloc $malloc failed" }
        $libs["$lib-$malloc"] = (Get-ChildItem $dir -File | Where-Object { $_.Extension -in @(".a", ".lib") } | Select-Object -First 1).FullName
    }
}
# The manifest that asks Windows for the Segment Heap, linked into the host as a resource.
@'
<?xml version="1.0" encoding="UTF-8" standalone="yes"?>
<assembly xmlns="urn:schemas-microsoft-com:asm.v1" manifestVersion="1.0">
  <application xmlns="urn:schemas-microsoft-com:asm.v3">
    <windowsSettings>
      <heapType xmlns="http://schemas.microsoft.com/SMI/2020/WindowsSettings">SegmentHeap</heapType>
    </windowsSettings>
  </application>
</assembly>
'@ | Set-Content -Encoding ascii (Join-Path $out "segment-heap.manifest")
'1 24 "segment-heap.manifest"' | Set-Content -Encoding ascii (Join-Path $out "segment-heap.rc")
Push-Location $out
& windres segment-heap.rc -O coff -o segment-heap.o
Pop-Location
if ($LASTEXITCODE -ne 0) { throw "windres failed" }
$segObj = Join-Path $out "segment-heap.o"
$exes = @{}
foreach ($sc in $scenarios) {
    foreach ($malloc in @("system", "segment", "mimalloc")) {
        $lib = $sc.lib
        $libAlloc = if ($malloc -eq "segment") { "system" } else { $malloc }
        $extra = @()
        if ($malloc -eq "segment") { $extra += $segObj }
        $dir = Join-Path $out "$lib-$libAlloc"
        $exe = Join-Path $out "$($sc.name)-$malloc.exe"
        & gcc -O2 -std=c11 "-I$dir" "-D$($lib.ToUpper())_STATIC" "-DLIBHEADER=<$lib.h>" "-DRT=${lib}_runtime" "-DCREATE=${lib}_runtime_create" `
            "-DDESTROY=${lib}_runtime_destroy" "-DCALL=$($sc.call)" "-DWORK=$($sc.work)" "-DTRIM=${lib}_memory_trim" "-DCALLS=$($sc.calls)" `
            (Join-Path $here "host.c") $libs["$lib-$libAlloc"] @extra -o $exe -lpsapi -ladvapi32
        if ($LASTEXITCODE -ne 0) { throw "host did not build: $($sc.name) $malloc" }
        $exes["$($sc.name)-$malloc"] = $exe
    }
}

$raw = Join-Path $out "raw.txt"
Set-Content $raw ""
$samples = @{}
foreach ($sc in $scenarios) {
    for ($run = 0; $run -lt $Runs; $run++) {
        $all = @("system", "segment", "mimalloc")
        $order = @(0, 1, 2 | ForEach-Object { $all[($_ + $run) % 3] })
        foreach ($malloc in $order) {
            $line = & $exes["$($sc.name)-$malloc"]
            if ($LASTEXITCODE -ne 0) { throw "host failed: $($sc.name) $malloc" }
            Add-Content $raw "$($sc.name) $malloc $line"
            foreach ($pair in ($line -split " ")) {
                if ($pair -match "^(\w+)=(\d+)/(\d+)$") {
                    $k = "$($sc.name)|$malloc|$($Matches[1])"
                    if (-not $samples.ContainsKey("$k|a")) { $samples["$k|a"] = @(); $samples["$k|b"] = @() }
                    $samples["$k|a"] += [double]$Matches[2]
                    $samples["$k|b"] += [double]$Matches[3]
                }
            }
        }
    }
}
$rows = foreach ($sc in $scenarios) {
    foreach ($malloc in @("system", "segment", "mimalloc")) {
        $k = "$($sc.name)|$malloc"
        $o = [ordered]@{ scenario = $sc.name; malloc = $malloc }
        foreach ($step in @("start", "created", "called", "rest", "trimmed", "destroyed", "peak")) {
            $o[$step] = "{0} / {1}" -f (Median $samples["$k|$step|a"]), (Median $samples["$k|$step|b"])
        }
        $o["ms_per_call"] = "{0:0.00} ({1:0.00}-{2:0.00})" -f ((Median $samples["$k|time|a"]) / 1000 / $sc.calls), (($samples["$k|time|a"] | Measure-Object -Minimum).Minimum / 1000 / $sc.calls), (($samples["$k|time|a"] | Measure-Object -Maximum).Maximum / 1000 / $sc.calls)
        [pscustomobject]$o
    }
}
$rows | ConvertTo-Json | Set-Content (Join-Path $out "summary.json")
$rows | Format-Table -AutoSize | Out-String -Width 300
