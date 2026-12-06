# Builds LilyFrame's native libraries for Windows x64 and puts each in its package's native\win-x64\, where project.pad
# names it, for run-tests.sh and frog publish. The libraries are not committed. The same steps as build-natives.sh.
#
#   $env:LILYFRAME = 'C:\path\to\lilyframe'; .\Packages\lilyframe\build-natives.ps1
#   $env:CARGO_TARGET_DIR = 'D:\target'; $env:CARGO_BUILD_JOBS = '6'   # optional
#   .\Packages\lilyframe\build-natives.ps1 -NoBuild                      # copy what an earlier build left
#
# lilyframe.cronet's real library (lfnet.dll, Chromium's //net) is not built here: no build of it exists. LilyFrame's
# stand-in is built instead and put in cronet\.native-test\win-x64\, which frog publish does not pack.
param([switch]$NoBuild)
$ErrorActionPreference = 'Stop'

# cargo writes its progress to stderr. Windows PowerShell 5.1 makes each such line an error record when the
# script's output is redirected (a log), which 'Stop' would end the script on: cargo's exit code decides instead.
function Invoke-Cargo {
    $ErrorActionPreference = 'Continue'
    & cargo @args 2>&1 | ForEach-Object { "$_" }
    if ($LASTEXITCODE -ne 0) { throw "cargo $args failed in $(Get-Location)" }
}

$here = $PSScriptRoot
if (-not $env:LILYFRAME) { throw 'set $env:LILYFRAME to a LilyFrame checkout' }
$lilyframe = $env:LILYFRAME
if (-not $env:CARGO_TARGET_DIR) { $env:CARGO_TARGET_DIR = Join-Path $lilyframe 'target' }
$target = $env:CARGO_TARGET_DIR
$rid = 'win-x64'

$crates = @(
    @('jsbridge', 'lilyframe-jsbridge', 'lilyframe_jsbridge'),
    @('compiler', 'lilyframe-compiler', 'lilyframe_compiler'),
    @('ui', 'lilyframe-ui', 'lilyframe_ui'),
    @('webview', 'lilyframe-webview', 'lilyframe_webview'),
    @('host', 'lilyframe-host', 'lilyframe_host')
)

foreach ($c in $crates) {
    $folder, $crate, $stem = $c
    if (-not $NoBuild) {
        Write-Output "== cargo build --release --lib ($crate)"
        Push-Location (Join-Path $lilyframe "native\$crate")
        try {
            Invoke-Cargo build --release --lib
        } finally { Pop-Location }
    }
    $built = Join-Path $target "release\$stem.dll"
    if (-not (Test-Path $built)) { throw "not built: $built" }
    $dest = Join-Path $here "$folder\native\$rid"
    New-Item -ItemType Directory -Force $dest | Out-Null
    # The .pdb stays in the build folder: the package carries the DLL alone.
    Copy-Item $built $dest -Force
}

if (-not $NoBuild) {
    Write-Output '== cargo build --release --example lfnet-stand-in (lilyframe-cronet''s stand-in, for the tests only)'
    Push-Location (Join-Path $lilyframe 'native\lilyframe-cronet')
    try {
        Invoke-Cargo build --release --example lfnet-stand-in
    } finally { Pop-Location }
}
$testDest = Join-Path $here "cronet\.native-test\$rid"
New-Item -ItemType Directory -Force $testDest | Out-Null
Copy-Item (Join-Path $target 'release\examples\lfnet_stand_in.dll') (Join-Path $testDest 'lfnet.dll') -Force

# lilyframe_webview.dll loads Microsoft's WebView2Loader.dll from its own folder at the first view: the package ships
# it beside the library (webview\project.pad, webview\LICENSE). It comes from the WebView2 SDK's NuGet package, the
# version webview\project.pad's upstream names; $env:WEBVIEW2_LOADER points at another copy.
$loader = $env:WEBVIEW2_LOADER
if (-not $loader) {
    $nuget = if ($env:NUGET_PACKAGES) { $env:NUGET_PACKAGES } else { Join-Path $env:USERPROFILE '.nuget\packages' }
    $loader = Join-Path $nuget 'microsoft.web.webview2\1.0.4314.35\runtimes\win-x64\native\WebView2Loader.dll'
}
if (-not (Test-Path $loader)) {
    throw "WebView2Loader.dll not found at $($loader): restore NuGet's Microsoft.Web.WebView2 1.0.4314.35, or set `$env:WEBVIEW2_LOADER"
}
Copy-Item $loader (Join-Path $here "webview\native\$rid") -Force

# Every DLL in one folder too, to copy as it is to the machine that publishes, where
# `FROM=<that folder> RID=win-x64 Packages/lilyframe/build-natives.sh` puts each in its package.
$gathered = Join-Path $here ".natives\$rid"
New-Item -ItemType Directory -Force $gathered | Out-Null
foreach ($c in $crates) { Copy-Item (Join-Path $here "$($c[0])\native\$rid\$($c[2]).dll") $gathered -Force }
Copy-Item (Join-Path $testDest 'lfnet.dll') $gathered -Force
Copy-Item (Join-Path $here "webview\native\$rid\WebView2Loader.dll") $gathered -Force
Write-Output "== LilyFrame $(git -C $lilyframe rev-parse HEAD)"
Write-Output "== gathered in $gathered"

Write-Output "== native\$rid"
foreach ($c in $crates) { Get-ChildItem (Join-Path $here "$($c[0])\native\$rid") | Format-Table Name, Length -HideTableHeaders }
Get-ChildItem $testDest | Format-Table Name, Length -HideTableHeaders
