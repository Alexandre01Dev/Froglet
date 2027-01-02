# Froglet native preview for 64-bit Windows. Runs in user space, no administrator required.
& {
    $ErrorActionPreference = 'Stop'
    if ($env:OS -ne 'Windows_NT' -or [Environment]::Is64BitOperatingSystem -ne $true) {
        throw 'Use this installer on Windows x64. See https://froglet.run/en/install for other platforms.'
    }
    $machine = if ($env:PROCESSOR_ARCHITEW6432) { $env:PROCESSOR_ARCHITEW6432 } else { $env:PROCESSOR_ARCHITECTURE }
    if ($machine -ne 'AMD64') { throw "This Windows preview requires an x64 system. Detected $machine." }
    Write-Warning 'Experimental Windows x64 build. Run frog doctor after installation.'
    $base = 'https://get.froglet.run'
    $root = Join-Path $env:USERPROFILE '.frog\native'
    $id = [Guid]::NewGuid().ToString('N')
    $tmp = Join-Path $root ".download-$id"
    $null = New-Item -Type Directory -Path $tmp -Force
    try {
        $manifest = (Invoke-RestMethod "$base/native-win-x64.txt" -MaximumRedirection 0 -TimeoutSec 30).Trim()
        if ($manifest -cnotmatch '^([a-f0-9]{40}) ([a-f0-9]{64})$') { throw 'Invalid release manifest.' }
        $revision = $Matches[1]
        $expected = $Matches[2]
        $zip = Join-Path $tmp 'frog.zip'
        Invoke-WebRequest "$base/frog-$revision-win-x64.zip" -UseBasicParsing -MaximumRedirection 0 -TimeoutSec 180 -OutFile $zip
        if ((Get-FileHash -LiteralPath $zip -Algorithm SHA256).Hash -ne $expected) { throw 'Archive checksum mismatch.' }
        $staged = Join-Path $tmp 'release'
        Expand-Archive -LiteralPath $zip -DestinationPath $staged
        $meta = Get-Content -LiteralPath (Join-Path $staged 'VERSION')
        if ($meta.Count -ne 3 -or $meta[1] -cne $revision -or $meta[2] -cne 'win-x64') { throw 'Wrong release or platform.' }
        foreach ($file in 'bin\frog.exe','runtime\llvm\fletllvm-full-rt.c','runtime\native\froglet-rt.c') {
            if (!(Test-Path -LiteralPath (Join-Path $staged $file) -PathType Leaf)) { throw "Missing $file" }
        }
        $version = & (Join-Path $staged 'bin\frog.exe') --version
        if ($LASTEXITCODE -ne 0 -or $version -cne $meta[0] -or $version -cnotmatch '^frog \d+\.\d+\.\d+(?:-[a-z0-9]+(?:[.-][a-z0-9]+)*)? \(native Froglet, zero \.NET\)$') {
            throw 'Cannot start this native Froglet build. Your previous install is unchanged.'
        }
        $release = Join-Path $root "$revision-win-x64-$id"
        Move-Item -LiteralPath $staged -Destination $release
        $bin = Join-Path $release 'bin'
        if ($env:FROG_NO_MODIFY_PATH -ne '1') {
            $oldBin = '^' + [regex]::Escape($root) + '\\[a-f0-9]{40}-win-x64-[a-f0-9]{32}\\bin$'
            $userPath = [Environment]::GetEnvironmentVariable('Path', 'User')
            $other = @($userPath -split ';' | Where-Object { $_ -and $_ -notmatch $oldBin })
            [Environment]::SetEnvironmentVariable('Path', (@($bin) + $other) -join ';', 'User')
            $env:Path = "$bin;$env:Path"
        }
        Write-Host "$version installed in $bin"
        Write-Host 'Try frog doctor, then frog new hello. Nothing else is needed: Clang is for --clang and frog build --lib only.'
    } finally {
        if (Test-Path -LiteralPath $tmp) { Remove-Item -LiteralPath $tmp -Recurse -Force }
    }
}
