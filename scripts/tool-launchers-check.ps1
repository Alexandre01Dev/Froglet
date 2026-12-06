# Checks the Windows launchers of `frog tool install` (Docs/PACKAGES.md, "Command-line tools") end to end: a package
# with a command is published to a folder registry and installed into a throwaway FROG_HOME whose bin holds a
# published frog.exe; its launcher (a hard link to frog.exe) is run from PowerShell and from cmd.exe with arguments
# those shells would mangle if a batch file re-read them. Each must reach the command exactly and the command's Int
# must be the exit code. Also: a stale launcher (frog.exe replaced since) still runs, and frog tool relink renews it.
#
#   powershell -File scripts\tool-launchers-check.ps1                 # publishes Tools\FrogCli for win-x64 first
#   powershell -File scripts\tool-launchers-check.ps1 -Frog C:\path\frog.exe
param([string]$Frog)
$ErrorActionPreference = 'Stop'

$repo = Split-Path -Parent $PSScriptRoot
$work = Join-Path ([IO.Path]::GetTempPath()) ("frog-launchers-" + [Guid]::NewGuid().ToString('N').Substring(0, 8))
$env:FROG_HOME = Join-Path $work 'home'
$env:NO_COLOR = '1'
$bin = Join-Path $env:FROG_HOME 'bin'
New-Item -ItemType Directory -Force $bin, (Join-Path $work 'pkg'), (Join-Path $work 'registry') | Out-Null
$failures = 0
function Fail([string]$message) { Write-Host "FAIL: $message"; $script:failures++ }

try {
    if ($Frog) {
        Copy-Item $Frog (Join-Path $bin 'frog.exe')
    } else {
        dotnet publish (Join-Path $repo 'Tools\FrogCli\FrogCli.csproj') -r win-x64 -c Release -m:2 -nologo -v q -o $bin | Out-Null
        if ($LASTEXITCODE -ne 0) { throw 'dotnet publish failed' }
    }
    $frog = Join-Path $bin 'frog.exe'

    # Without a byte order mark: Windows PowerShell's -Encoding utf8 writes one.
    $utf8 = [Text.UTF8Encoding]::new($false)
    [IO.File]::WriteAllText((Join-Path $work 'pkg\project.pad'), @'
project alice.argv {
    version = "1.0.0"
    froglet = "0.1"
    description = "Prints its arguments"
    license = "MIT"
    include std
    commands { argv = main }
}
'@, $utf8)
    [IO.File]::WriteAllText((Join-Path $work 'pkg\argv.flet'), @'
export fun main(args: List<String>): Int {
    for (word in args) { print("[" + word + "]") }
    return args.length
}
'@, $utf8)
    Push-Location (Join-Path $work 'pkg')
    & $frog publish --registry (Join-Path $work 'registry') --plain | Out-Null
    & $frog tool install alice.argv --registry (Join-Path $work 'registry') --allow-new --plain | Out-Null
    Pop-Location
    $launcher = Join-Path $bin 'argv.exe'
    if (-not (Test-Path $launcher)) { Fail "no launcher at $launcher" }
    if ((Get-Item $launcher).Length -ne (Get-Item $frog).Length) { Fail 'the launcher is not frog.exe' }
    if (Get-ChildItem $bin -Include *.cmd, *.bat, *.ps1 -Recurse) { Fail 'a script launcher was written' }

    [Console]::OutputEncoding = [Text.UTF8Encoding]::new($false)
    # PowerShell 5.1 itself drops an empty argument and strips embedded quotes before any program sees them (fixed in
    # PowerShell 7.3); those two are checked only from pwsh and cmd.exe.
    $words = @('a b', 'back\slash\', 'trail\\', '%PATH%', '$HOME', '&|<>^', '!x', 'é 漢', '--', '-x', '--plain', '*')
    $expected = ($words | ForEach-Object { "[$_]" }) -join "`n"
    $output = (& $launcher @words) -join "`n"
    if ($output -ne $expected) { Fail "PowerShell: arguments changed:`n$output" }
    if ($LASTEXITCODE -ne $words.Count) { Fail "PowerShell: exit code $LASTEXITCODE, expected $($words.Count)" }
    Write-Host 'ok: powershell'

    if (Get-Command pwsh -ErrorAction SilentlyContinue) {
        $quoted = @('"q"', '', 'x"y')
        $output = (pwsh -NoProfile -Command "& '$launcher' '`"q`"' '' 'x`"y'") -join "`n"
        if ($output -ne (($quoted | ForEach-Object { "[$_]" }) -join "`n")) { Fail "pwsh: arguments changed:`n$output" }
        Write-Host 'ok: pwsh'
    } else {
        Write-Host 'skip: pwsh not installed'
    }

    # cmd.exe: what reaches the program is what cmd's own parsing leaves, and nothing parses it a second time. The
    # line is written to a batch file of the test's (PowerShell 5.1 would mangle its quotes on the way to cmd /c).
    $driver = Join-Path $work 'driver.cmd'
    [IO.File]::WriteAllText($driver, "@`"$launcher`" `"a b`" `"`" `"&|<>^`" `"%%PATH%%`" ^&^| plain`r`n@exit /b %ERRORLEVEL%`r`n",
        [Text.Encoding]::ASCII)
    $output = (cmd /d /c $driver) -join "`n"
    if ($output -ne "[a b]`n[]`n[&|<>^]`n[%PATH%]`n[&|]`n[plain]") { Fail "cmd: arguments changed:`n$output" }
    if ($LASTEXITCODE -ne 6) { Fail "cmd: exit code $LASTEXITCODE, expected 6" }
    Write-Host 'ok: cmd'

    # A link to frog.exe under a name commands.json does not list runs nothing: one line on stderr, exit 1, and frog's
    # own commands are not reachable through it.
    $orphan = Join-Path $bin 'orphan.exe'
    New-Item -ItemType HardLink -Path $orphan -Target $frog | Out-Null
    $errFile = Join-Path $work 'orphan.err'
    $proc = Start-Process -FilePath $orphan -ArgumentList 'tool', 'uninstall', 'alice.argv' -NoNewWindow -Wait -PassThru `
        -RedirectStandardOutput (Join-Path $work 'orphan.out') -RedirectStandardError $errFile
    $stderr = [IO.File]::ReadAllText($errFile)
    if ($proc.ExitCode -ne 1) { Fail "orphan launcher: exit code $($proc.ExitCode), expected 1" }
    if ([IO.File]::ReadAllText((Join-Path $work 'orphan.out')).Length -ne 0) { Fail 'orphan launcher: it wrote to stdout' }
    if ($stderr -notmatch 'orphan: no installed tool has this command') { Fail "orphan launcher: unexpected error: $stderr" }
    if (-not (Test-Path $launcher)) { Fail 'orphan launcher: it ran frog tool uninstall' }
    Remove-Item $orphan
    Write-Host 'ok: a launcher commands.json does not list only reports an error'

    # frog.exe replaced (as frog update --self does): the old link forwards to the new frog, relink renews it.
    $old = Join-Path $bin 'frog.exe.old-test'
    Move-Item $frog $old
    Copy-Item $old $frog
    (Get-Item $frog).LastWriteTimeUtc = (Get-Date).ToUniversalTime()
    $output = (& $launcher 'stale') -join "`n"
    if ($output -ne '[stale]') { Fail "a stale launcher does not run: $output" }
    & $frog tool relink --plain | Out-Null
    if ((Get-Item $launcher).LastWriteTimeUtc -ne (Get-Item $frog).LastWriteTimeUtc) { Fail 'relink did not renew the launcher' }
    Write-Host 'ok: stale launcher and relink'

    & $frog tool uninstall alice.argv --plain | Out-Null
    if (Test-Path $launcher) { Fail 'uninstall left the launcher' }
    Write-Host 'ok: uninstall'
}
finally {
    Pop-Location -ErrorAction SilentlyContinue
    Remove-Item -Recurse -Force $work -ErrorAction SilentlyContinue
}
if ($failures -ne 0) { Write-Host "$failures failure(s)"; exit 1 }
Write-Host 'all launcher checks passed'
