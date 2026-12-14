# Run from a checkout with the debug CLI built and a JDK on PATH.
$ErrorActionPreference = 'Stop'
$cli = Join-Path $PSScriptRoot '../../../Tools/FrogCli/bin/Debug/net10.0/frog.dll'
$expected = @('max = 11','wide = 4294967297, narrow = 2','abs = 42','abs float = 1.5','hypot = 5','hex = ff','bits = 8','parsed = 255')
$work = Join-Path ([IO.Path]::GetTempPath()) ('frog-java-import-' + [guid]::NewGuid().ToString('N'))
New-Item -ItemType Directory -Path $work | Out-Null
Push-Location $PSScriptRoot
try {
    foreach ($release in 8, 17) {
        $jar = Join-Path $work "sample-$release.jar"
        & dotnet $cli build --target jvm --java-release $release main.flet -o $jar
        if ($LASTEXITCODE -ne 0) { throw "JVM build for release $release failed" }
        $lines = @(& java -Xverify:all -jar $jar)
        if ($LASTEXITCODE -ne 0 -or $lines.Count -ne 9 -or
            ($lines[0..7] -join "`n") -cne ($expected -join "`n") -or $lines[8] -notmatch '^java = [0-9]+(\.[0-9]+)*$') {
            throw "Unexpected JVM output for release $release at $jar, got $($lines -join ', ')"
        }
        Write-Output "Release $release passed ($($lines[8])) at $jar"
    }

    # Distinct ordinary functions with the same JVM signature still need a diagnostic.
    Copy-Item -LiteralPath 'project.pad' -Destination $work
    Set-Location -LiteralPath $work
    foreach ($module in 'first', 'second') {
        @('target jvm', 'export fun shared(n: Int): Int { return n + 4; }') | Set-Content "$module.flet" -Encoding ascii
    }
    @('target jvm', 'include first as one', 'include second as two',
      'print(one.shared(4))', 'print(two.shared(4))') | Set-Content main.flet -Encoding ascii
    $diagnostic = & dotnet $cli build --target jvm main.flet -o collision.jar 2>&1 | Out-String
    if ($LASTEXITCODE -eq 0 -or $diagnostic -notmatch 'FLETJVM1005.*shared' -or (Test-Path collision.jar)) {
        throw "Expected an ordinary method collision, got $diagnostic"
    }
    Write-Output 'Ordinary method collision refused as expected.'
} finally {
    Pop-Location
}
