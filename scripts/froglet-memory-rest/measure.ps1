# Measures a Froglet --lib at rest, with malloc (the default) and with mimalloc (--malloc mimalloc), on this machine.
# Answers QUESTIONS-froglet-memory.md Q2: mimalloc becomes the Windows default only if its private bytes at rest are lower by at
# least 1 MB. Needs dotnet and a C compiler (MinGW gcc by default). From the repository root:
#
#   powershell -ExecutionPolicy Bypass -File scripts\froglet-memory-rest\measure.ps1
#
# Prints one row per library and allocator: medians over -Runs runs, in KiB, resident / private, after one call,
# after a 300 ms pause, after <lib>_memory_trim. "small" does nothing (the runtime's own cost); "page" builds and
# drops 200 000 strings.
param([string]$Cc = "gcc", [int]$Runs = 5, [string]$Out = (Join-Path ([IO.Path]::GetTempPath()) "froglet-memory-rest"))
$ErrorActionPreference = "Stop"
$here = $PSScriptRoot
$root = (Resolve-Path (Join-Path $here "..\..")).Path
New-Item -ItemType Directory -Force -Path $Out | Out-Null

Write-Host "Building frog..."
dotnet build (Join-Path $root "Tools\FrogCli\FrogCli.csproj") -c Release -o (Join-Path $Out "frog") | Out-Null
if ($LASTEXITCODE -ne 0) { throw "Tools/FrogCli did not build" }
$frog = Get-ChildItem (Join-Path $Out "frog") -File | Where-Object { $_.Name -in @("frog.exe", "frog") } | Select-Object -First 1
if ($null -eq $frog) { throw "frog was not found in $Out\frog" }
$isWindowsHost = [Environment]::OSVersion.Platform -eq [PlatformID]::Win32NT
$system = if ($isWindowsHost) { @("-lpsapi", "-ladvapi32") } else { @("-lm", "-lpthread") }

function Median([long[]]$values) { $sorted = @($values | Sort-Object); return $sorted[[int][Math]::Floor($sorted.Count / 2)] }

$rows = @()
foreach ($lib in @("small", "page")) {
    $call = if ($lib -eq "small") { "small_hello" } else { "page_load" }
    $work = if ($lib -eq "small") { "1" } else { "200000" }
    foreach ($malloc in @("system", "mimalloc")) {
        $dir = Join-Path $Out "$lib-$malloc"
        if (Test-Path $dir) { Remove-Item -Recurse -Force $dir }
        & $frog.FullName build --lib (Join-Path $here "$lib.flet") --static --cc $Cc --malloc $malloc -o $dir | Out-Null
        if ($LASTEXITCODE -ne 0) { throw "frog build --lib $lib --malloc $malloc failed" }
        $archive = Get-ChildItem $dir -File | Where-Object { $_.Extension -in @(".a", ".lib") } | Select-Object -First 1
        if ($null -eq $archive) { throw "no static library in $dir" }
        $exe = Join-Path $dir "host.exe"
        # <LIB>_STATIC: without it the header declares the exports dllimport, and a static archive does not link.
        & $Cc -O2 -std=c11 "-I$dir" "-D$($lib.ToUpper())_STATIC" "-DLIBHEADER=<$lib.h>" "-DRT=${lib}_runtime" "-DCREATE=${lib}_runtime_create" `
            "-DDESTROY=${lib}_runtime_destroy" "-DCALL=$call" "-DWORK=$work" "-DTRIM=${lib}_memory_trim" `
            (Join-Path $here "host.c") $archive.FullName -o $exe @system
        if ($LASTEXITCODE -ne 0) { throw "the host did not build for $lib / $malloc" }
        $samples = @{}
        for ($run = 0; $run -lt $Runs; $run++) {
            $line = & $exe
            if ($LASTEXITCODE -ne 0) { throw "the host failed for $lib / $malloc" }
            foreach ($pair in ($line -split " ")) {
                if ($pair -match "^(\w+)=(\d+)/(\d+)$") {
                    foreach ($kind in @("r", "p")) { if (-not $samples.ContainsKey("$($Matches[1])$kind")) { $samples["$($Matches[1])$kind"] = @() } }
                    $samples["$($Matches[1])r"] += [long]$Matches[2]
                    $samples["$($Matches[1])p"] += [long]$Matches[3]
                }
            }
        }
        $row = [ordered]@{ library = $lib; malloc = $malloc }
        foreach ($step in @("called", "rest", "trimmed")) {
            $row[$step] = "{0} / {1}" -f (Median $samples["${step}r"]), (Median $samples["${step}p"])
        }
        $row["restPrivate"] = Median $samples["restp"]
        $rows += [pscustomobject]$row
    }
}

$rows | Format-Table library, malloc, called, rest, trimmed -AutoSize | Out-String | Write-Host
foreach ($lib in @("small", "page")) {
    $malloc = ($rows | Where-Object { $_.library -eq $lib -and $_.malloc -eq "system" }).restPrivate
    $mimalloc = ($rows | Where-Object { $_.library -eq $lib -and $_.malloc -eq "mimalloc" }).restPrivate
    Write-Host ("{0}: private at rest, malloc {1} KiB, mimalloc {2} KiB, mimalloc lower by {3} KiB" -f $lib, $malloc, $mimalloc, ($malloc - $mimalloc))
}
$gain = ($rows | Where-Object { $_.library -eq "page" -and $_.malloc -eq "system" }).restPrivate - `
        ($rows | Where-Object { $_.library -eq "page" -and $_.malloc -eq "mimalloc" }).restPrivate
if ($gain -ge 1024) { Write-Host "Q2: mimalloc is lower at rest by at least 1 MB: switch this platform to mimalloc." }
else { Write-Host "Q2: mimalloc is not lower at rest by 1 MB: keep malloc on this platform." }
