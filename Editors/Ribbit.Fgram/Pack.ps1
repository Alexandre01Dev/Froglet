# Package the web extension in a fresh directory to avoid stale fingerprinted WASM files.
param([Parameter(Mandatory=$true)][string]$Destination)
$ErrorActionPreference = 'Stop'
$root = $ExecutionContext.SessionState.Path.GetUnresolvedProviderPathFromPSPath($Destination)
if ((Test-Path -LiteralPath $root) -or (Test-Path -LiteralPath "$root.zip")) {
    throw 'Choose an unused package directory.'
}
$publish = Join-Path ([IO.Path]::GetTempPath()) ("ribbit-publish-" + [Guid]::NewGuid().ToString('N'))
& dotnet publish "$PSScriptRoot/Ribbit.Fgram.csproj" -c Release -o $publish -p:NuGetAudit=false
if ($LASTEXITCODE) {throw 'Failed to publish the WebAssembly worker.'}
$web = "$publish/wwwroot"
if (!(Test-Path -LiteralPath "$web/module.js") -or !(Test-Path -LiteralPath "$web/_framework/dotnet.js")) {
    throw 'Missing web assets.'
}
[void][IO.Directory]::CreateDirectory("$root/assets")
Copy-Item -Path "$web/*" -Destination "$root/assets" -Recurse
Copy-Item -LiteralPath "$PSScriptRoot/fgram.fletx","$PSScriptRoot/Install.ps1" -Destination $root
Copy-Item -LiteralPath "$PSScriptRoot/../../Docs/RIBBIT-FGRAM.md" -Destination "$root/README.md"
Add-Type -AssemblyName System.IO.Compression.FileSystem
[IO.Compression.ZipFile]::CreateFromDirectory($root, "$root.zip", [IO.Compression.CompressionLevel]::Fastest, $true)
Write-Output "$root.zip"
