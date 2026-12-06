# Checks the Windows launchers of `frog tool install` (Docs/PACKAGES.md, "Command-line tools") end to end: a package
# with a command is published to a folder registry and installed into a throwaway FROG_HOME whose bin holds a
# published frog.exe; its launcher (a hard link to frog.exe) is run from PowerShell and from cmd.exe with arguments
# those shells would mangle if a batch file re-read them. Each must reach the command exactly and the command's Int
# must be the exit code. Also: a stale launcher (frog.exe replaced since) still runs, and frog tool relink renews it;
# a project's tools { } answer to their bare names inside it, only once frog install put them in place unchanged.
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

    # Bare names (shims): a project's tools { } answer to their command names inside the project, at the version its
    # frog.lock pins, once frog install put them in place; elsewhere the installed tool answers, or nothing does.
    $registry = Join-Path $work 'registry'
    Push-Location (Join-Path $work 'pkg')
    [IO.File]::WriteAllText((Join-Path $work 'pkg\project.pad'), ([IO.File]::ReadAllText((Join-Path $work 'pkg\project.pad')) -replace '1\.0\.0', '2.0.0'), $utf8)
    [IO.File]::WriteAllText((Join-Path $work 'pkg\argv.flet'), @'
export fun main(args: List<String>): Int {
    for (word in args) { print("<" + word + ">") }
    return args.length
}
'@, $utf8)
    & $frog publish --registry $registry --plain | Out-Null
    Pop-Location
    New-Item -ItemType Directory -Force (Join-Path $work 'pond'), (Join-Path $work 'app\src\deep') | Out-Null
    [IO.File]::WriteAllText((Join-Path $work 'pond\project.pad'), @'
project alice.pond {
    version = "0.1.0"
    froglet = "0.1"
    description = "Says where it runs"
    license = "MIT"
    include std
    commands { pond = main }
    json-errors { pond = 1 }
}
'@, $utf8)
    [IO.File]::WriteAllText((Join-Path $work 'pond\pond.flet'), @'
export fun main(args: List<String>): Int {
    print("pond")
    return 0
}
'@, $utf8)
    Push-Location (Join-Path $work 'pond')
    & $frog publish --registry $registry --plain | Out-Null
    Pop-Location
    $app = Join-Path $work 'app'
    [IO.File]::WriteAllText((Join-Path $app 'project.pad'), @'
project bob.app {
    version = "0.1.0"
    froglet = "0.1"
    tools {
        alice.argv = "^2.0.0"
        alice.pond = "^0.1.0"
    }
}
'@, $utf8)
    $pond = Join-Path $bin 'pond.exe'
    Push-Location $app
    & $frog install --registry $registry --allow-new --plain | Out-Null
    if ($LASTEXITCODE -ne 0) { Fail "frog install of the project's tools: exit code $LASTEXITCODE" }
    Pop-Location
    if (-not (Test-Path $pond)) { Fail 'frog install wrote no command for the project tool pond' }

    Push-Location (Join-Path $app 'src\deep')
    $output = (& $launcher 'in') -join "`n"
    if ($output -ne '<in>') { Fail "in the project, argv does not run the project's 2.0.0: $output" }
    $output = (& $pond) -join "`n"
    if ($output -ne 'pond') { Fail "in the project, pond does not run: $output" }
    $which = (& $frog tool which argv --json) -join "`n" | ConvertFrom-Json
    if ($which.runs -ne 'project' -or $which.version -ne '2.0.0') { Fail "frog tool which argv in the project: $($which.runs) $($which.version)" }
    Pop-Location
    Write-Host 'ok: in the project, the bare names run its tools'

    Push-Location $work
    $output = (& $launcher 'out') -join "`n"
    if ($output -ne '[out]') { Fail "outside the project, argv does not run the installed 1.0.0: $output" }
    $proc = Start-Process -FilePath $pond -NoNewWindow -Wait -PassThru -WorkingDirectory $work `
        -RedirectStandardOutput (Join-Path $work 'pond.out') -RedirectStandardError (Join-Path $work 'pond.err')
    if ($proc.ExitCode -ne 1) { Fail "outside the project, pond: exit code $($proc.ExitCode), expected 1" }
    if ([IO.File]::ReadAllText((Join-Path $work 'pond.err')) -notmatch "Nothing here answers to 'pond'") { Fail 'outside the project, pond: unexpected error' }
    Pop-Location
    Write-Host 'ok: outside it, the installed tool or a message'

    # A changed file in .frog/tools (or a folder committed to the repository) is never run; frog install replaces it.
    $planted = Get-ChildItem (Join-Path $app '.frog\tools\alice.argv\commands') -Recurse -File | Select-Object -First 1
    Add-Content -LiteralPath $planted.FullName -Value '// planted'
    $proc = Start-Process -FilePath $launcher -ArgumentList 'x' -NoNewWindow -Wait -PassThru -WorkingDirectory $app `
        -RedirectStandardOutput (Join-Path $work 'planted.out') -RedirectStandardError (Join-Path $work 'planted.err')
    if ($proc.ExitCode -ne 1) { Fail "a changed project tool ran: exit code $($proc.ExitCode)" }
    if ([IO.File]::ReadAllText((Join-Path $work 'planted.out')).Length -ne 0) { Fail 'a changed project tool wrote to stdout' }
    if ([IO.File]::ReadAllText((Join-Path $work 'planted.err')) -notmatch 'frog install') { Fail 'a changed project tool: no hint to frog install' }
    Push-Location $app
    & $frog install --registry $registry --plain | Out-Null
    $output = (& $launcher 'again') -join "`n"
    if ($output -ne '<again>') { Fail "frog install did not put the project tool back: $output" }
    Pop-Location
    Write-Host 'ok: a changed project tool is refused until frog install'

    # A tool that declares json-errors gets frog's refusals as one JSON line when its command line holds --json.
    $planted = Get-ChildItem (Join-Path $app '.frog\tools\alice.pond\commands') -Recurse -File | Select-Object -First 1
    Add-Content -LiteralPath $planted.FullName -Value '// planted'
    $proc = Start-Process -FilePath $pond -ArgumentList 'view', '--serve', '--json' -NoNewWindow -Wait -PassThru -WorkingDirectory $app `
        -RedirectStandardOutput (Join-Path $work 'json.out') -RedirectStandardError (Join-Path $work 'json.err')
    $lines = @([IO.File]::ReadAllLines((Join-Path $work 'json.out')))
    if ($proc.ExitCode -ne 1) { Fail "json refusal: exit code $($proc.ExitCode)" }
    if ($lines.Count -ne 1) { Fail "json refusal: $($lines.Count) lines on stdout" }
    elseif (-not $lines[0].StartsWith('{"pond":1,"error":"untrusted","message":')) { Fail "json refusal: $($lines[0])" }
    elseif (($lines[0] | ConvertFrom-Json).command -ne 'pond view') { Fail "json refusal: command $(($lines[0] | ConvertFrom-Json).command)" }
    if ([IO.File]::ReadAllText((Join-Path $work 'json.err')).Length -ne 0) { Fail 'json refusal: it wrote to stderr' }
    # Without --json: text, as before.
    $proc = Start-Process -FilePath $pond -ArgumentList 'view' -NoNewWindow -Wait -PassThru -WorkingDirectory $app `
        -RedirectStandardOutput (Join-Path $work 'text.out') -RedirectStandardError (Join-Path $work 'text.err')
    if ([IO.File]::ReadAllText((Join-Path $work 'text.out')).Length -ne 0 -or
        [IO.File]::ReadAllText((Join-Path $work 'text.err')) -notmatch 'frog install') { Fail 'a refusal without --json is not text' }
    Push-Location $app
    & $frog install --registry $registry --plain | Out-Null
    Pop-Location
    Write-Host 'ok: json-errors: one JSON line with --json, text without'

    # The installed tool goes, the name stays for the project; --shim removes it.
    & $frog tool uninstall alice.argv --plain | Out-Null
    if (-not (Test-Path $launcher)) { Fail 'uninstall removed a command the project still uses' }
    Push-Location $app
    $output = (& $launcher 'kept') -join "`n"
    if ($output -ne '<kept>') { Fail "after uninstall, argv in the project: $output" }
    Pop-Location
    & $frog tool uninstall --shim argv --plain | Out-Null
    & $frog tool uninstall --shim pond --plain | Out-Null
    if ((Test-Path $launcher) -or (Test-Path $pond)) { Fail 'uninstall --shim left a command' }
    Write-Host 'ok: uninstall and uninstall --shim'
}
finally {
    Pop-Location -ErrorAction SilentlyContinue
    Remove-Item -Recurse -Force $work -ErrorAction SilentlyContinue
}
if ($failures -ne 0) { Write-Host "$failures failure(s)"; exit 1 }
Write-Host 'all launcher checks passed'
