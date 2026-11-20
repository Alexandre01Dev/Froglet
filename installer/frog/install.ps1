# Installs `frog`, the command-line tool of Froglet, into %USERPROFILE%\.frog\bin. The binary is standalone: it
# embeds the .NET runtime, so nothing else needs to be installed. macOS and Linux have install.sh next to this file.
#
#   irm <where this script is published>/install.ps1 | iex                 # download, then ask about PATH
#   $env:FROG_YES = '1'; irm <where this script is published>/install.ps1 | iex   # add it to PATH without asking
#   .\install.ps1 -From frog-win-x64.zip                                    # a downloaded archive or frog.exe
#
# Parameters (or, when piped into iex, the environment variables in brackets)
#   -Yes            add frog to the user's PATH without asking            [FROG_YES=1]
#   -NoModifyPath   never change PATH (only print what to do)              [FROG_NO_MODIFY_PATH=1]
#   -From <path>    install this frog.exe or .zip instead of downloading  [FROG_FROM]
#
# Environment
#   FROG_HOME            where frog lives (default %USERPROFILE%\.frog); the binary goes to $FROG_HOME\bin
#   FROG_DOWNLOAD_BASE   the folder (URL) holding frog-<platform>.zip and its .sha256 (default below)
#
# Windows PowerShell 5.1 and PowerShell 7 both work. The file is plain ASCII, so it reads the same piped through irm
# or run from disk under any code page.
param(
    [switch]$Yes,
    [switch]$NoModifyPath,
    [string]$From = ''
)

$ErrorActionPreference = 'Stop'
Set-StrictMode -Version 2.0

$DefaultDownloadBase = 'https://gitlab.dreamnetwork.cloud/Alexandre01/FrogEngine-Csharp/-/releases/permalink/latest/downloads'

function Stop-Install([string]$Message, [string]$Hint = '') {
    Write-Host "error: $Message" -ForegroundColor Red
    if ($Hint) { Write-Host "  -> $Hint" }
    # `exit` would close the window of someone who piped the script into iex; throwing ends only the script.
    throw 'frog was not installed.'
}

if ($env:FROG_YES -eq '1') { $Yes = $true }
if ($env:FROG_NO_MODIFY_PATH -eq '1') { $NoModifyPath = $true }
if (-not $From -and $env:FROG_FROM) { $From = $env:FROG_FROM }

$FrogHome = if ($env:FROG_HOME) { $env:FROG_HOME } else { Join-Path $env:USERPROFILE '.frog' }
$Bin = Join-Path $FrogHome 'bin'

# ---- platform ----

$architecture = [System.Runtime.InteropServices.RuntimeInformation]::OSArchitecture.ToString()
switch ($architecture) {
    'X64' { $rid = 'win-x64' }
    'Arm64' { $rid = 'win-arm64' }
    default { Stop-Install "unsupported processor: $architecture." 'frog exists for x64 and arm64.' }
}
$archive = "frog-$rid.zip"

# Windows PowerShell 5.1 does not offer TLS 1.2 by default.
try {
    [Net.ServicePointManager]::SecurityProtocol = [Net.ServicePointManager]::SecurityProtocol -bor [Net.SecurityProtocolType]::Tls12
} catch { }

$work = Join-Path ([System.IO.Path]::GetTempPath()) ('frog-' + [guid]::NewGuid().ToString('N'))
New-Item -ItemType Directory -Path $work | Out-Null

try {
    # ---- what to install ----

    function Get-Download([string]$Url, [string]$File) {
        try {
            $ProgressPreference = 'SilentlyContinue'
            Invoke-WebRequest -Uri $Url -OutFile $File -UseBasicParsing
            return $true
        } catch {
            return $false
        }
    }

    if (-not $From) {
        $base = if ($env:FROG_DOWNLOAD_BASE) { $env:FROG_DOWNLOAD_BASE } else { $DefaultDownloadBase }
        $base = $base.TrimEnd('/')
        Write-Host "Downloading frog for $rid..."
        $downloaded = Join-Path $work $archive
        if (-not (Get-Download "$base/$archive" $downloaded)) {
            Stop-Install "could not download $base/$archive" "Check the connection, or give an archive: .\install.ps1 -From $archive"
        }
        $sumFile = Join-Path $work "$archive.sha256"
        if (Get-Download "$base/$archive.sha256" $sumFile) {
            $expected = ((Get-Content -Raw $sumFile).Trim() -split '\s+')[0].ToLowerInvariant()
            $actual = (Get-FileHash -Algorithm SHA256 $downloaded).Hash.ToLowerInvariant()
            if ($expected -ne $actual) {
                Stop-Install 'the downloaded archive is corrupt (unexpected SHA-256 checksum).' 'Run the installer again.'
            }
        } else {
            Write-Host "warning: no $archive.sha256 next to the archive, its checksum was not verified." -ForegroundColor Yellow
        }
        $From = $downloaded
    } elseif ($From -match '^https://') {
        $downloaded = Join-Path $work ([System.IO.Path]::GetFileName(([uri]$From).AbsolutePath))
        if (-not (Get-Download $From $downloaded)) { Stop-Install "could not download $From" }
        $From = $downloaded
    } elseif ($From -match '^http://') {
        Stop-Install "refused: $From is not encrypted." 'Use an https:// address.'
    } elseif (-not (Test-Path -LiteralPath $From -PathType Leaf)) {
        Stop-Install "file not found: $From" 'Build frog first: Tools/FrogCli/publish.sh win-x64'
    }

    $unpacked = Join-Path $work 'unpacked'
    New-Item -ItemType Directory -Path $unpacked | Out-Null
    if ($From -match '\.zip$') {
        Expand-Archive -LiteralPath $From -DestinationPath $unpacked -Force
    } else {
        Copy-Item -LiteralPath $From -Destination (Join-Path $unpacked 'frog.exe')
    }
    $candidate = Join-Path $unpacked 'frog.exe'
    if (-not (Test-Path -LiteralPath $candidate)) {
        Stop-Install "the archive $([System.IO.Path]::GetFileName($From)) holds no frog.exe."
    }
    # A file downloaded by a browser is marked as coming from the Internet; frog is about to be checked anyway.
    Unblock-File -LiteralPath $candidate -ErrorAction SilentlyContinue

    # Run it before installing it, so a broken or foreign binary never replaces a working frog.
    $version = ''
    try { $version = (& $candidate --version 2>$null | Select-Object -First 1) } catch { }
    if (-not ($version -like 'frog *')) {
        Stop-Install "this binary does not start, or is not frog ($rid)." "Check that it was built for $rid."
    }

    $target = Join-Path $Bin 'frog.exe'
    $previous = ''
    if (Test-Path -LiteralPath $target) {
        try { $previous = (& $target --version 2>$null | Select-Object -First 1) } catch { }
    }
    New-Item -ItemType Directory -Path $Bin -Force | Out-Null
    Copy-Item -LiteralPath $candidate -Destination $target -Force

    # ---- PATH ----

    $userPath = [Environment]::GetEnvironmentVariable('Path', 'User')
    if (-not $userPath) { $userPath = '' }
    $entries = $userPath -split ';' | Where-Object { $_ -ne '' } | ForEach-Object { $_.TrimEnd('\') }
    $onUserPath = $entries -contains $Bin.TrimEnd('\')
    $pathChanged = $false
    if (-not $onUserPath -and -not $NoModifyPath) {
        $answer = 'n'
        if ($Yes) {
            $answer = 'y'
        } elseif ([Environment]::UserInteractive -and $Host.UI.RawUI) {
            $answer = Read-Host 'Add frog to your user PATH? [Y/n]'
            if (-not $answer) { $answer = 'y' }
        }
        if ($answer -match '^[yY]') {
            $newPath = if ($userPath) { $userPath.TrimEnd(';') + ';' + $Bin } else { $Bin }
            [Environment]::SetEnvironmentVariable('Path', $newPath, 'User')
            $pathChanged = $true
        }
    }
    if (($env:Path -split ';') -notcontains $Bin) { $env:Path = "$Bin;$env:Path" }

    # ---- done ----

    if ($previous -and $previous -ne $version) {
        $title = "$version installed (replaces $previous)"
    } elseif ($previous) {
        $title = "$version reinstalled"
    } else {
        $title = "$version installed"
    }
    Write-Host ''
    Write-Host '     .-.   .-.'
    Write-Host "    ( o )-( o )     $title" -ForegroundColor Green
    Write-Host "  .-'         '-.   $target"
    Write-Host " (   '._____.'   )"
    Write-Host "  '-..._______..-'"
    Write-Host ''
    if ($pathChanged) {
        Write-Host 'User PATH updated: new terminals will find frog (this one does too).'
    } elseif (-not $onUserPath) {
        Write-Host "frog works in this terminal. For the next ones, add $Bin to your user PATH."
    }
    Write-Host ''
    Write-Host 'To start:'
    Write-Host '  frog new hello'
    Write-Host '  cd hello'
    Write-Host '  frog run'
} finally {
    Remove-Item -LiteralPath $work -Recurse -Force -ErrorAction SilentlyContinue
}
