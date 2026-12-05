# Publishes a folder written by installer/release/build-release.sh as the Forgejo release frog-v<version> of the
# froglet repository, then uploads every file of the folder to it.
#
#   .\installer\release\publish-release.ps1 -Dir artifacts\release\0.1.0
#   .\installer\release\publish-release.ps1 -Dir artifacts\release\0.1.0 -Draft     # look at it before it counts
#
# Run it on the PC that holds the Forgejo token: $env:FORGEJO_TOKEN, else %USERPROFILE%\.config\forgejo\token. The
# token is handed to curl.exe through a header file in the temporary folder, deleted at the end, never on the command
# line. The release's tag is created on the commit release.json names, so build and publish the same checkout.
# A release that already exists is never replaced: bump FrogVersion.Text (Froglet.Packages/FrogHttpRegistry.cs).
param(
    [Parameter(Mandatory = $true)][string]$Dir,
    [switch]$Draft,
    [string]$Forge = 'https://forge.home.taillet.net',
    [string]$Repository = 'alexandre/froglet'
)

$ErrorActionPreference = 'Stop'
Set-StrictMode -Version 2.0

$Dir = (Resolve-Path -LiteralPath $Dir).Path
$manifest = Get-Content -Raw -LiteralPath (Join-Path $Dir 'release.json') | ConvertFrom-Json
$version = $manifest.version
$tag = $manifest.tag
$commit = $manifest.commit
if (-not $version -or -not $tag -or -not $commit) { throw "release.json in $Dir names no version, tag or commit." }

$token = $env:FORGEJO_TOKEN
if (-not $token) {
    $tokenFile = Join-Path $env:USERPROFILE '.config\forgejo\token'
    if (-not (Test-Path -LiteralPath $tokenFile)) { throw "No token: set `$env:FORGEJO_TOKEN or write $tokenFile." }
    $token = (Get-Content -Raw -LiteralPath $tokenFile).Trim()
}
$api = "$Forge/api/v1/repos/$Repository"
$headerFile = Join-Path ([System.IO.Path]::GetTempPath()) ('frog-publish-' + [guid]::NewGuid().ToString('N') + '.txt')
[System.IO.File]::WriteAllText($headerFile, "Authorization: token $token`n", (New-Object System.Text.UTF8Encoding $false))

function Invoke-Forge([string[]]$Arguments) {
    $output = & curl.exe -sS --fail-with-body -H "@$headerFile" @Arguments
    if ($LASTEXITCODE -ne 0) { throw "curl failed ($LASTEXITCODE): $output" }
    return $output
}

try {
    & curl.exe -s -o NUL -w '%{http_code}' -H "@$headerFile" "$api/releases/tags/$tag" | Set-Variable status
    if ($status -eq '200') { throw "The release $tag already exists on $Forge. Bump the version instead of replacing it." }

    $notes = "frog $version`n`nWindows: frog-setup-$version-win-x64.exe, or ``irm $Forge/$Repository/releases/download/$tag/install.ps1 | iex```n" +
        "macOS, Linux: ``curl -fsSL $Forge/$Repository/releases/download/$tag/install.sh | sh``, or Homebrew (installer/homebrew/README.md)`n" +
        "Then: ``frog setup`` (language server, VS Code extension, FrogLight), ``frog doctor```n`nBuilt from $commit."
    $body = @{
        tag_name = $tag
        target_commitish = $commit
        name = "frog $version"
        body = $notes
        draft = [bool]$Draft
        prerelease = $false
    } | ConvertTo-Json -Compress
    $bodyFile = Join-Path ([System.IO.Path]::GetTempPath()) ('frog-release-' + [guid]::NewGuid().ToString('N') + '.json')
    [System.IO.File]::WriteAllText($bodyFile, $body, (New-Object System.Text.UTF8Encoding $false))
    try {
        $release = Invoke-Forge @('-X', 'POST', '-H', 'Content-Type: application/json', '--data-binary', "@$bodyFile", "$api/releases") | ConvertFrom-Json
    } finally {
        Remove-Item -LiteralPath $bodyFile -Force -ErrorAction SilentlyContinue
    }
    Write-Host "Release $tag created (id $($release.id)) on $commit."

    $files = Get-ChildItem -LiteralPath $Dir -File | Where-Object { -not $_.Name.StartsWith('.') } | Sort-Object Name
    foreach ($file in $files) {
        Write-Host ("  {0,-44} {1,10:N0} bytes" -f $file.Name, $file.Length)
        Invoke-Forge @('-X', 'POST', '-F', "attachment=@$($file.FullName)",
            "$api/releases/$($release.id)/assets?name=$([uri]::EscapeDataString($file.Name))") | Out-Null
    }
    Write-Host ''
    Write-Host "Published: $Forge/$Repository/releases/tag/$tag"
    if (Test-Path -LiteralPath (Join-Path $Dir 'frog.rb')) {
        Write-Host 'The Homebrew tap takes frog.rb: bash installer/homebrew/update-tap.sh' (Join-Path $Dir 'frog.rb')
    }
} finally {
    Remove-Item -LiteralPath $headerFile -Force -ErrorAction SilentlyContinue
}
