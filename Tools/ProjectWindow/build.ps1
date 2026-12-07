# Builds frog's project window into a folder FrogLight opens (`frog new --gui`, `frog config --gui`):
#
#   project.native.html   the page, its components' templates written in by the native build
#   project.css           styles/project.moss, compiled
#   project.webmanifest   the app's window (no system frame: the page's top bar)
#   .lily/froglet/project.dll (.so, .dylib)   the components and their logic, compiled to native code
#
#   pwsh Tools/ProjectWindow/build.ps1 [-Frog <frog.exe>] [-Out <folder>] [-Cc <clang>]
#
# The native build needs a C compiler (clang; on Windows inside the MSVC environment, which this script sets up from
# Visual Studio's vcvars64.bat when cl's headers are not already there). frog ships the folder as project-window\ beside
# itself (installer/release/build-release.sh --project-window).
param(
    [string]$Frog = "frog",
    [string]$Out = "",
    [string]$Cc = ""
)
$ErrorActionPreference = "Stop"
$here = Split-Path -Parent $MyInvocation.MyCommand.Path
if ($Out -eq "") { $Out = Join-Path $here "site" }
$Out = [IO.Path]::GetFullPath($Out)
$web = Join-Path $here "dist"

function Invoke-Frog([string[]]$arguments) {
    # FLET4203 (a capability that no module reaches) is a warning on stderr; the exit code says whether it built.
    $old = $ErrorActionPreference; $ErrorActionPreference = "Continue"
    & $Frog @arguments 2>&1 | ForEach-Object { "$_" } | Where-Object { $_ -notmatch "FLET4203|RemoteException" } | Write-Host
    $code = $LASTEXITCODE
    $ErrorActionPreference = $old
    if ($code -ne 0) { throw "frog $($arguments -join ' ') failed ($code)" }
}

Push-Location $here
try {
    if (Test-Path $Out) { Remove-Item -Recurse -Force $Out }
    New-Item -ItemType Directory -Force $Out | Out-Null
    Invoke-Frog @("build", "--target", "web", "src", "-o", $web)
    Copy-Item (Join-Path $web "project.css") $Out
    Copy-Item (Join-Path $here "src\project.webmanifest") $Out
    Copy-Item (Join-Path $here "src\project.html") (Join-Path $Out "project.native.html")

    if ($Cc -eq "") {
        $clang = Get-Command clang -ErrorAction SilentlyContinue
        if ($clang) { $Cc = $clang.Source }
        elseif (Test-Path "C:\Program Files\LLVM\bin\clang.exe") { $Cc = "C:\Program Files\LLVM\bin\clang.exe" }
        else { throw "No C compiler: install clang (LLVM) or pass -Cc." }
    }
    $lib = Join-Path $Out ".lily\froglet"
    $page = Join-Path $Out "project.native.html"
    $frogPath = (Get-Command $Frog).Source
    $native = "`"$frogPath`" build --lib src/project.fletx --shared -o `"$lib`" --page `"$page`" --cc `"$Cc`""
    $vcvars = $null
    if ($IsWindows -or $env:OS -eq "Windows_NT") {
        $vswhere = "${env:ProgramFiles(x86)}\Microsoft Visual Studio\Installer\vswhere.exe"
        if (Test-Path $vswhere) {
            $vs = & $vswhere -latest -products * -requires Microsoft.VisualStudio.Component.VC.Tools.x86.x64 -property installationPath
            if ($vs) { $vcvars = Join-Path $vs "VC\Auxiliary\Build\vcvars64.bat" }
        }
    }
    if ($vcvars -and (Test-Path $vcvars)) {
        & $env:ComSpec /c "call `"$vcvars`" >nul && cd /d `"$here`" && $native 2>&1" | Where-Object { $_ -notmatch "FLET4203" } | Write-Host
    } else {
        Invoke-Expression "& $native"
    }
    if ($LASTEXITCODE -ne 0) { throw "the native build failed ($LASTEXITCODE)" }
    # The C sources and the header are the build's: the window needs the library alone.
    Get-ChildItem $lib -Force | Where-Object { $_.Name -notmatch '^project\.(dll|so|dylib)$' } | Remove-Item -Recurse -Force
    Write-Host "Project window built in $Out"
} finally {
    Pop-Location
}
