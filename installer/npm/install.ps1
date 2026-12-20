# Installs frog, the Froglet command written in Froglet, on Windows with no Node.js. It takes the same two tarballs
# that npm would (froglet and froglet-win32-x64) from the npm registry and lays them out in %USERPROFILE%\.frog
# (DESIGN-ZERO-CONFIG.md):
#   bin\frog.exe   checked against the SHA-256 that froglet's checksums.json gives
#   ai\            the rules, examples and starters that frog brief and frog new --template read
#   runtime\       the C runtime
# It then puts bin\ on the user's Path (registry), unless FROG_NO_MODIFY_PATH=1.
#
#   irm <site>/install.ps1 | iex                then: frog new my-site --template lilyframe
#
# FROGLET_REGISTRY (default https://registry.npmjs.org), FROGLET_VERSION (default: the registry's latest), FROG_HOME.
# It needs tar.exe (Windows 10 1803 and later). It runs nothing it downloaded, except frog version at the end.
$ErrorActionPreference = 'Stop'

$registry = if ($env:FROGLET_REGISTRY) { $env:FROGLET_REGISTRY.TrimEnd('/') } else { 'https://registry.npmjs.org' }
$frogHome = if ($env:FROG_HOME) { $env:FROG_HOME } else { Join-Path $env:USERPROFILE '.frog' }
$arch = [System.Runtime.InteropServices.RuntimeInformation]::OSArchitecture
if ($arch -ne [System.Runtime.InteropServices.Architecture]::X64) {
    throw "install.ps1: no Froglet build for Windows $arch yet (win32-x64 only)."
}
$platform = 'froglet-win32-x64'

$tmp = Join-Path ([System.IO.Path]::GetTempPath()) ("froglet-" + [System.Guid]::NewGuid().ToString('N'))
New-Item -ItemType Directory -Force $tmp | Out-Null
try {
    $version = $env:FROGLET_VERSION
    if (-not $version) {
        $doc = Invoke-RestMethod "$registry/froglet"
        $version = $doc.'dist-tags'.latest
        if (-not $version) { throw "install.ps1: no latest version of froglet in $registry" }
    }
    Write-Host "Installing frog $version ($platform) into $frogHome"
    Invoke-WebRequest "$registry/froglet/-/froglet-$version.tgz" -OutFile (Join-Path $tmp 'froglet.tgz') -UseBasicParsing
    Invoke-WebRequest "$registry/$platform/-/$platform-$version.tgz" -OutFile (Join-Path $tmp 'binary.tgz') -UseBasicParsing
    foreach ($name in 'froglet', 'binary') {
        $dir = Join-Path $tmp $name
        New-Item -ItemType Directory -Force $dir | Out-Null
        tar -xzf (Join-Path $tmp "$name.tgz") -C $dir
        if ($LASTEXITCODE -ne 0) { throw "install.ps1: tar could not unpack $name.tgz" }
    }
    $sums = Get-Content -Raw (Join-Path $tmp 'froglet\package\checksums.json') | ConvertFrom-Json
    $expected = $sums.$platform
    if (-not $expected) { throw "install.ps1: froglet $version holds no checksum for $platform" }
    $binary = Join-Path $tmp 'binary\package\bin\frog.exe'
    $actual = (Get-FileHash -Algorithm SHA256 $binary).Hash.ToLowerInvariant()
    if ($actual -ne $expected) {
        throw "install.ps1: $platform $version does not match its checksum (expected $expected, found $actual); nothing was installed"
    }

    $bin = Join-Path $frogHome 'bin'
    New-Item -ItemType Directory -Force $bin | Out-Null
    Copy-Item -Force $binary (Join-Path $bin 'frog.exe')
    foreach ($part in 'ai', 'runtime') {
        $target = Join-Path $frogHome $part
        if (Test-Path $target) { Remove-Item -Recurse -Force $target }
        Copy-Item -Recurse (Join-Path $tmp "froglet\package\$part") $target
    }
} finally {
    Remove-Item -Recurse -Force $tmp -ErrorAction SilentlyContinue
}

if ($env:FROG_NO_MODIFY_PATH -ne '1') {
    $userPath = [Environment]::GetEnvironmentVariable('Path', 'User')
    $parts = if ($userPath) { $userPath -split ';' } else { @() }
    if ($parts -notcontains $bin) {
        [Environment]::SetEnvironmentVariable('Path', (@($bin) + $parts | Where-Object { $_ }) -join ';', 'User')
    }
    $env:Path = "$bin;$env:Path"
    Write-Host "Programs started from now on find frog (this window too)."
} else {
    Write-Host "frog is not on Path (FROG_NO_MODIFY_PATH=1): run $bin\frog.exe."
}
& (Join-Path $bin 'frog.exe') version
Write-Host "A LilyFrame site:  frog new my-site --template lilyframe; cd my-site; frog build"
Write-Host "An AI agent reads the project's AGENTS.md; Claude Code also runs frog fix --hook after each edit."
