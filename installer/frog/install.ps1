# Installs `frog`, the command-line tool of Froglet, into %USERPROFILE%\.frog\bin. The native archive includes
# the runtime sources and fletvm. macOS and Linux have install.sh next to this file;
# Windows also has a setup program (frog-setup-<version>-win-x64.exe) in the same release.
# The release's ai\ folder (the language's text, starters and examples for an AI agent) goes to ~\.frog\ai.
# PATH is the user's Path in the registry, which every new process reads. Without a console to ask (an agent, a
# script), frog is added to it: -NoModifyPath prevents it.
#
#   irm <release>/install.ps1 | iex                         # download the newest release, then ask about PATH
#   $env:FROG_YES = '1'; irm <release>/install.ps1 | iex    # add it to PATH without asking
#   .\install.ps1 -From frog-win-x64.zip                    # a downloaded archive or frog.exe
#
# Parameters (or, when piped into iex, the environment variables in brackets)
#   -Yes            add frog to the user's PATH without asking            [FROG_YES=1]
#   -NoModifyPath   never change PATH (only print what to do)              [FROG_NO_MODIFY_PATH=1]
#   -From <path>    install this frog.exe or .zip instead of downloading  [FROG_FROM]
#   -NoRegistry     do not write the package registry to ~\.frog\config   [FROG_NO_REGISTRY=1]
#
# Environment
#   FROG_HOME            where frog lives (default %USERPROFILE%\.frog); the binary goes to $FROG_HOME\bin
#   FROG_DOWNLOAD_BASE   a release folder (URL) holding frog-<platform>.zip and its .sha256, instead of the forge's
#                        newest frog-v* release
#   FROG_DOWNLOAD_TOKEN  a Forgejo token, sent to the forge only, when the forge asks for one
#
# Windows PowerShell 5.1 and PowerShell 7 both work. The file is plain ASCII, so it reads the same piped through irm
# or run from disk under any code page.
param(
    [switch]$Yes,
    [switch]$NoModifyPath,
    [string]$From = '',
    [switch]$Setup,
    [switch]$NoRegistry
)

$ErrorActionPreference = 'Stop'
Set-StrictMode -Version 2.0

# Keep these equal to FrogToolchain's constants (Froglet.Packages/FrogToolchain.cs).
$Forge = 'https://forge.home.taillet.net'
$ForgeRepository = 'alexandre/froglet'
$TagPrefix = 'frog-v'
$RegistryUrl = 'http://192.168.0.81:8790'

function Stop-Install([string]$Message, [string]$Hint = '') {
    Write-Host "error: $Message" -ForegroundColor Red
    if ($Hint) { Write-Host "  -> $Hint" }
    # `exit` would close the window of someone who piped the script into iex; throwing ends only the script.
    throw 'frog was not installed.'
}

if ($env:FROG_YES -eq '1') { $Yes = $true }
if ($env:FROG_NO_MODIFY_PATH -eq '1') { $NoModifyPath = $true }
if (-not $From -and $env:FROG_FROM) { $From = $env:FROG_FROM }
if ($Setup -or $env:FROG_SETUP -eq '1') { throw 'Use the built-in frog lsp. Legacy setup is available from aa94f6bcfba4.' }
if ($env:FROG_NO_REGISTRY -eq '1') { $NoRegistry = $true }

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

    # The token goes to the forge only, never to another host a variable names.
    function Get-Headers([string]$Url) {
        if ($env:FROG_DOWNLOAD_TOKEN -and ([uri]$Url).Host -eq ([uri]$Forge).Host) {
            return @{ Authorization = "token $($env:FROG_DOWNLOAD_TOKEN)" }
        }
        return @{}
    }

    function Get-Download([string]$Url, [string]$File) {
        try {
            $ProgressPreference = 'SilentlyContinue'
            Invoke-WebRequest -Uri $Url -OutFile $File -UseBasicParsing -Headers (Get-Headers $Url)
            return $true
        } catch {
            return $false
        }
    }

    # The newest frog-v* release of the forge (the repository may hold other releases).
    function Get-LatestBase {
        $api = "$Forge/api/v1/repos/$ForgeRepository/releases?limit=50"
        try {
            $releases = Invoke-RestMethod -Uri $api -UseBasicParsing -Headers (Get-Headers $api)
        } catch {
            $status = $null
            try { $status = [int]$_.Exception.Response.StatusCode } catch { }
            if ($status -eq 401 -or $status -eq 403) {
                Stop-Install "the forge refused the request ($status)." 'It needs a token: $env:FROG_DOWNLOAD_TOKEN = ''<token>'', or give a release folder: $env:FROG_DOWNLOAD_BASE.'
            }
            Stop-Install "could not reach $Forge." "Check the connection, or give an archive: .\install.ps1 -From $archive"
        }
        $best = $null
        $bestVersion = $null
        foreach ($release in @($releases)) {
            if ($release.draft -or $release.prerelease -or -not ($release.tag_name -like "$TagPrefix*")) { continue }
            $text = $release.tag_name.Substring($TagPrefix.Length) -replace '[-+].*$', ''
            $version = $null
            if (-not [version]::TryParse($text, [ref]$version)) { continue }
            if (-not $bestVersion -or $version -gt $bestVersion) { $best = $release.tag_name; $bestVersion = $version }
        }
        if (-not $best) { Stop-Install "the forge has no frog release yet ($ForgeRepository, tags $TagPrefix*)." }
        return "$Forge/$ForgeRepository/releases/download/$best"
    }

    if (-not $From) {
        $base = if ($env:FROG_DOWNLOAD_BASE) { $env:FROG_DOWNLOAD_BASE } else { Get-LatestBase }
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
        Stop-Install "file not found: $From" 'Use a full native archive.'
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
    if (-not ($version -like 'frog *native Froglet*')) {
        Stop-Install "this binary does not start, or is not frog ($rid)." "Check that it was built for $rid."
    }

    foreach ($part in @('fletvm.exe', 'fletvm_tier.dll', 'fletvm_jit.dll', 'runtime\native\froglet-rt.c', 'runtime\llvm\fletllvm-full-rt.c',
                        'runtime\llvm\fletllvm-allocator.h', 'runtime\llvm\fletllvm-froglet-rt.c', 'runtime\llvm\fletllvm-graph-world.c')) {
        if (-not (Test-Path -LiteralPath (Join-Path $unpacked $part) -PathType Leaf)) { Stop-Install "Missing $part." }
    }
    foreach ($part in @('bin\frog.exe', 'bin\fletvm.exe', 'bin\fletvm_jit.dll', 'bin\fletvm_tier.dll', 'runtime', 'ai')) {
        if (Test-Path -LiteralPath (Join-Path $FrogHome $part)) { Stop-Install 'Choose a new FROG_HOME for side-by-side installation.' }
    }
    $target = Join-Path $Bin 'frog.exe'
    $previous = ''
    if (Test-Path -LiteralPath $target) {
        try { $previous = (& $target --version 2>$null | Select-Object -First 1) } catch { }
    }
    New-Item -ItemType Directory -Path $Bin -Force | Out-Null
    Copy-Item -LiteralPath (Join-Path $unpacked 'runtime') -Destination (Join-Path $FrogHome 'runtime') -Recurse
    Copy-Item -LiteralPath (Join-Path $unpacked 'fletvm.exe') -Destination $Bin
    Copy-Item -LiteralPath (Join-Path $unpacked 'fletvm_tier.dll') -Destination $Bin
    Copy-Item -LiteralPath (Join-Path $unpacked 'fletvm_jit.dll') -Destination $Bin
    Copy-Item -LiteralPath $candidate -Destination $target

    # The agent's folder replaces the one of an earlier install, whole: a file the new release dropped goes too.
    # Releases up to 0.1.2 have none.
    $ai = Join-Path $FrogHome 'ai'
    $aiInstalled = $false
    $aiSource = Join-Path $unpacked 'ai'
    if (Test-Path -LiteralPath (Join-Path $aiSource 'README.md')) {
        if (Test-Path -LiteralPath $ai) { Remove-Item -LiteralPath $ai -Recurse -Force }
        Copy-Item -LiteralPath $aiSource -Destination $ai -Recurse
        $aiInstalled = $true
    }

    # ---- PATH ----

    # A question needs a console whose input is the keyboard: an agent's PowerShell is "interactive" but redirected.
    $canAsk = [Environment]::UserInteractive -and $Host.UI.RawUI -and -not [Console]::IsInputRedirected
    $userPath = [Environment]::GetEnvironmentVariable('Path', 'User')
    if (-not $userPath) { $userPath = '' }
    $entries = $userPath -split ';' | Where-Object { $_ -ne '' } | ForEach-Object { $_.TrimEnd('\') }
    $onUserPath = $entries -contains $Bin.TrimEnd('\')
    $pathChanged = $false
    if (-not $onUserPath -and -not $NoModifyPath) {
        $answer = 'n'
        if ($Yes) {
            $answer = 'y'
        } elseif ($canAsk) {
            $answer = Read-Host 'Add frog to your user PATH? [Y/n]'
            if (-not $answer) { $answer = 'y' }
        } else {
            # An agent or a script: a frog it cannot find is worse than a PATH entry it did not ask for.
            $answer = 'y'
            Write-Host 'No console to ask: frog goes on your user PATH (-NoModifyPath leaves it alone).'
        }
        if ($answer -match '^[yY]') {
            $newPath = if ($userPath) { $userPath.TrimEnd(';') + ';' + $Bin } else { $Bin }
            [Environment]::SetEnvironmentVariable('Path', $newPath, 'User')
            $pathChanged = $true
        }
    }
    if (($env:Path -split ';') -notcontains $Bin) { $env:Path = "$Bin;$env:Path" }

    # ---- registry ----

    # The package registry, for every project, unless one is already chosen: FROG_REGISTRY (which wins over the
    # file, user variable included) or the file's line (frog reads ~\.frog\config).
    $config = Join-Path $FrogHome 'config'
    $registryWritten = $false
    $chosen = $env:FROG_REGISTRY
    if (-not $chosen) { $chosen = [Environment]::GetEnvironmentVariable('FROG_REGISTRY', 'User') }
    if (-not $NoRegistry -and -not $chosen) {
        $existing = if (Test-Path -LiteralPath $config) { Get-Content -LiteralPath $config } else { @() }
        if (-not ($existing | Where-Object { $_ -match '^\s*registry\s*=' })) {
            $lines = @($existing) + "registry = $RegistryUrl"
            [System.IO.File]::WriteAllText($config, (($lines -join "`n") + "`n"), (New-Object System.Text.UTF8Encoding $false))
            $registryWritten = $true
        }
    }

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
        Write-Host 'An editor or an agent started before now does not see frog until it is restarted.'
    } elseif (-not $onUserPath) {
        Write-Host "frog works in this terminal. For the next ones, add $Bin to your user PATH."
    }
    if ($registryWritten) {
        Write-Host "Package registry: $RegistryUrl (in $config)."
    }
    if ($aiInstalled) {
        Write-Host "For an AI agent: $(Join-Path $ai 'README.md') (the language's text, starters and examples, offline)."
    }

    # A first project, in a temporary folder: no network, no question, under a second. It shows that frog runs here.
    $check = Join-Path $work 'check'
    New-Item -ItemType Directory -Path $check | Out-Null
    $checked = ''
    try {
        Push-Location -LiteralPath $check
        try {
            & $target new hello *> $null
            if ($LASTEXITCODE -eq 0) {
                Set-Location -LiteralPath (Join-Path $check 'hello')
                $checked = (& $target run 2>$null | Select-Object -First 1)
                if ($LASTEXITCODE -ne 0) { $checked = '' }
            }
        } finally {
            Pop-Location
        }
    } catch { $checked = '' }
    if ($checked) {
        Write-Host "Checked: a new project runs here ($checked)."
    } else {
        Write-Host 'warning: a new project did not run here. frog doctor says what is missing.' -ForegroundColor Yellow
    }

    # ---- the rest: language server, VS Code extension, FrogLight ----

    Write-Host 'Editors can use this executable with lsp, debug or mcp.'
    Write-Host '  frog new hello            a project (frog new hello --ui: with a screen, ui\app.fletx and its style)'
    Write-Host '  cd hello'
    Write-Host '  frog run                  run it; frog test runs its tests'
    Write-Host '  frog run --native         compile it with a C compiler (clang or MSVC), then run it'
    Write-Host '  frog build --target web   build it for a browser, into ..\hello-web'
    Write-Host '  frog ai skills            give an AI agent the project''s skill and .mcp.json'
    Write-Host 'frog doctor shows what is installed around frog.'
} finally {
    Remove-Item -LiteralPath $work -Recurse -Force -ErrorAction SilentlyContinue
}
