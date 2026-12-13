# Run from a checkout with the debug CLI built and a JDK on PATH.
$ErrorActionPreference = 'Stop'
$cli = Join-Path $PSScriptRoot '../../../Tools/FrogCli/bin/Debug/net10.0/frog.dll'
$expected = @('max = 11','abs = 42','abs float = 1.5','hypot = 5','hex = ff','bits = 8','parsed = 255')
$work = Join-Path ([IO.Path]::GetTempPath()) ('frog-java-import-' + [guid]::NewGuid().ToString('N'))
New-Item -ItemType Directory -Path $work | Out-Null
Push-Location $PSScriptRoot
try {
    foreach ($release in 8, 17) {
        $jar = Join-Path $work "sample-$release.jar"
        & dotnet $cli build --target jvm --java-release $release main.flet -o $jar
        if ($LASTEXITCODE -ne 0) { throw "JVM build for release $release failed" }
        $lines = @(& java -jar $jar)
        if ($LASTEXITCODE -ne 0 -or $lines.Count -ne 8 -or
            ($lines[0..6] -join "`n") -cne ($expected -join "`n") -or $lines[7] -notmatch '^java = [0-9]+(\.[0-9]+)*$') {
            throw "Unexpected JVM output for release $release at $jar, got $($lines -join ', ')"
        }
        Write-Output "Release $release passed ($($lines[7])) at $jar"
    }
} finally {
    Pop-Location
}
