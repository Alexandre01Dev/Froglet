# One slice of Tools/FrogletBenchmarks' suite, for the sampled bench (README.md): the kernels given, 3 runs of 1 warm-up
# and 1 sample, every column once per run in the same order, native C built by clang -std=c11 -O2 in the MSVC
# environment. Started from PowerShell: vcvars64.bat run from Git Bash's cmd.exe leaves INCLUDE empty on this machine.
#
#   powershell -File Tools/Ccmel/bench/slice.ps1 integer,control
param([Parameter(Mandatory = $true)] [string] $Kernels, [string] $Out = "H:\ccmel-bench", [int] $Runs = 3,
    [int] $Warmups = 1, [int] $Repeats = 1)
$repo = (Resolve-Path "$PSScriptRoot\..\..\..").Path
$first = ($Kernels -split ",")[0]
$report = Join-Path $Out "suite-$first.md"
$log = Join-Path $Out "slice-$first.log"
if (Test-Path $report) { "* ${Kernels}: reported before"; exit 0 }
New-Item -ItemType Directory -Force (Join-Path $Out "tmp") | Out-Null
$vswhere = "${env:ProgramFiles(x86)}\Microsoft Visual Studio\Installer\vswhere.exe"
$vcvars = & $vswhere -products * -sort -property installationPath |
    ForEach-Object { Join-Path $_ "VC\Auxiliary\Build\vcvars64.bat" } | Where-Object { Test-Path $_ } | Select-Object -First 1
$binary = Join-Path $repo "Tools\FrogletBenchmarks\bin\Release\net10.0\FrogletBenchmarks.exe"
$tmp = Join-Path $Out "tmp"
$command = "`"$vcvars`" >nul 2>nul && set Platform= && set `"TMP=$tmp`" && set `"TEMP=$tmp`" && `"$binary`" --kernel $Kernels --runs $Runs --warmups $Warmups --repeats $Repeats --report `"$report`" > `"$log`" 2>&1"
cmd /c $command
$code = $LASTEXITCODE
Get-Content -Encoding UTF8 $log | Where-Object { $_ -match '^[a-z-]+: \d+ iterations|^  (C#|Froglet VM|Froglet IL|Froglet native C|C by hand)' } |
    ForEach-Object { $_.Substring(0, [Math]::Min(110, $_.Length)) }
"exit=$code"
