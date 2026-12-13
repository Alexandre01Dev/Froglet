# Integrate the extension into Ribbit's classic web host. Do not change the IDE's launcher.
param(
    [string]$Ribbit = "$env:USERPROFILE\develop\ribbit",
    [string]$Frog = "frog",
    [switch]$Uninstall
)
$ErrorActionPreference = 'Stop'
$root = (Resolve-Path -LiteralPath $Ribbit).Path
$demo = Join-Path $root 'demo'
$src = Join-Path $demo 'src'
$entry = Join-Path $src 'demo.fletx'
$page = Join-Path $src 'ribbit.html'
$adapter = Join-Path $src 'fgram.fletx'
$assets = Join-Path $demo 'dist/fgram'
$backup = Join-Path $demo '.frog/fgram-extension'
$bridge = Join-Path $PSScriptRoot 'fgram.fletx'
$web = Join-Path $PSScriptRoot 'assets'
$workbench = [IO.File]::ReadAllText((Join-Path $root 'ribbit/ui/workbench.fletx'))
if (!$workbench.Contains('var actionPicker:') -or !$workbench.Contains('var actionHandlers:')) {
    throw 'This extension requires Ribbit with the action picker API (0a41827 or later).'
}
$null = Get-Command $Frog -ErrorAction Stop
function Build-RibbitWeb {
    Push-Location $demo
    try {
        if (!(Test-Path -LiteralPath '.frog/state.json')) {
            & $Frog install
            if ($LASTEXITCODE) {throw 'Ribbit dependency resolution failed.'}
        }
        & $Frog build --target web src -o dist
        if ($LASTEXITCODE) {throw 'Ribbit web build failed.'}
    } finally {Pop-Location}
}
function Save-HostHashes {
    $values = @($entry,$page,$adapter) | ForEach-Object { (Get-FileHash -LiteralPath $_).Hash }
    [IO.File]::WriteAllLines("$backup/hashes.txt",[string[]]$values)
}
function Confirm-HostState {
    $hashes = [IO.File]::ReadAllLines("$backup/hashes.txt")
    $paths = @($entry,$page,$adapter)
    for ($i=0;$i -lt $paths.Count;$i++) {
        if ((Get-FileHash -LiteralPath $paths[$i]).Hash -ne $hashes[$i]) {
            throw "Local edits in $($paths[$i]). Preserve those changes before replacing the extension."
        }
    }
}
function Restore-Host {
    Copy-Item -LiteralPath "$backup/demo.fletx" -Destination $entry -Force
    Copy-Item -LiteralPath "$backup/ribbit.html" -Destination $page -Force
    if (Test-Path -LiteralPath $adapter) {Move-Item -LiteralPath $adapter -Destination "$backup/fgram.fletx"}
    if (Test-Path -LiteralPath $assets) {
        $resolved = (Resolve-Path -LiteralPath $assets).Path
        if ($resolved -ne [IO.Path]::GetFullPath("$demo/dist/fgram") -or (Get-Item -LiteralPath $assets).LinkType) {throw 'Unexpected extension folder.'}
        Move-Item -LiteralPath $assets -Destination "$backup/assets"
    }
    $saved = [IO.Path]::GetFullPath("$demo/.frog/fgram-extension")
    if ((Resolve-Path -LiteralPath $backup).Path -ne $saved -or (Get-Item -LiteralPath $backup).LinkType) {throw 'Unexpected recovery folder.'}
    Rename-Item -LiteralPath $backup -NewName ("fgram-previous-" + [Guid]::NewGuid().ToString('N'))
}
if ($Uninstall) {
    Confirm-HostState
    Restore-Host
    Build-RibbitWeb
    return
}
if (!(Test-Path -LiteralPath "$web/_framework/dotnet.js") -or !(Test-Path -LiteralPath "$web/plugin.js")) {
    throw 'Install from the extracted extension package, including its assets directory.'
}
$installed = Test-Path -LiteralPath "$backup/hashes.txt"
if ($installed) {
    Confirm-HostState
} else {
    if ((Test-Path -LiteralPath $adapter) -or (Test-Path -LiteralPath $assets) -or (Test-Path -LiteralPath $backup)) {
        throw 'Existing Fgram files found without an installation receipt.'
    }
    $code = [IO.File]::ReadAllText($entry)
    $html = [IO.File]::ReadAllText($page)
    $anchor = '    // ?terminal:'
    if (!$code.Contains($anchor) -or !$html.Contains('</body>') -or $code.Contains('installFgram(')) {
        throw 'This is not the supported classic web host. See the integration instructions.'
    }
    [void][IO.Directory]::CreateDirectory($backup)
    Copy-Item -LiteralPath $entry,$page -Destination $backup
}
try {
    if (!$installed) {
        $nl = [Environment]::NewLine
        $code = "import fgram.{installFgram};$nl" + $code.Replace($anchor,"    installFgram(wb);$nl$anchor")
        $html = $html.Replace('</body>','<script type="module" src="fgram/plugin.js"></script>' + $nl + '</body>')
        [IO.File]::WriteAllText($entry,$code)
        [IO.File]::WriteAllText($page,$html)
    }
    Copy-Item -LiteralPath $bridge -Destination $adapter -Force
    Build-RibbitWeb
    [void][IO.Directory]::CreateDirectory($assets)
    Copy-Item -Path "$web/*" -Destination $assets -Recurse -Force
    Save-HostHashes
    Write-Output 'Installed. Open the Ribbit web workbench and choose Create a language from F1.'
} catch {
    if (!$installed) { Restore-Host }
    throw
}
