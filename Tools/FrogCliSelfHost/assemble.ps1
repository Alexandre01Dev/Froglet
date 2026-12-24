# Assembles the unified pure-Froglet CLI source tree in Tools/FrogCliSelfHost/build/src
# by combining Tools/FletSelfHost, Tools/Ccmel/src/Ccmel, Tools/FletLlvm (under Llvm/), Tools/FletVm (under Vm/, for
# frog debug), and Tools/FrogCliSelfHost/src.
param(
    [string]$RepoRoot = (Resolve-Path (Join-Path $PSScriptRoot '..\..')).Path
)

$ErrorActionPreference = 'Stop'
$buildSrc = Join-Path $PSScriptRoot 'build\src'
if (Test-Path $buildSrc) {
    Remove-Item -Recurse -Force $buildSrc
}
New-Item -ItemType Directory -Force -Path $buildSrc | Out-Null

# 1. Copy Tools/FletSelfHost compiler modules
$selfHost = Join-Path $RepoRoot 'Tools\FletSelfHost'
Get-ChildItem -Path $selfHost -Directory | ForEach-Object {
    if ($_.Name -notin @('build', 'bin', 'obj')) {
        Copy-Item -Recurse -Force $_.FullName (Join-Path $buildSrc $_.Name)
    }
}
foreach ($topFile in @('CompileDriver.flet', 'Driver.flet')) {
    $p = Join-Path $selfHost $topFile
    if (Test-Path $p) {
        Copy-Item -Force $p (Join-Path $buildSrc $topFile)
    }
}

# 1b. TypeScript is a library (Bundled/interop.typescript): its front end under TypeScript/, and what its programs run, as a text
$typescript = Join-Path $selfHost 'Bundled\interop.typescript'
Copy-Item -Recurse -Force (Join-Path $typescript 'front') (Join-Path $buildSrc 'TypeScript')
$runtime = [System.IO.File]::ReadAllText((Join-Path $typescript 'runtime\typescript.flet'), [System.Text.UTF8Encoding]::new($false)).Replace("`r`n", "`n")
$quoted = $runtime.Replace('\', '\\').Replace('"', '\"').Replace('$', '\$').Replace("`n", '\n')
[System.IO.File]::WriteAllText((Join-Path $buildSrc 'TypeScript\TsRuntimeText.flet'),
    "// Written by Tools/FrogCliSelfHost/assemble.ps1 from Bundled/interop.typescript/runtime/typescript.flet.`n" +
    "export fun typescriptRuntime(): String {`n    return `"$quoted`";`n}`n", [System.Text.UTF8Encoding]::new($false))

# 2. Copy Ccmel bytecode writer & pure-Froglet Host/Numbers.flet
$ccmelSrc = Join-Path $RepoRoot 'Tools\Ccmel\src'
New-Item -ItemType Directory -Force -Path (Join-Path $buildSrc 'Ccmel') | Out-Null
Copy-Item -Force (Join-Path $ccmelSrc 'Ccmel\ByteSink.flet') (Join-Path $buildSrc 'Ccmel\ByteSink.flet')
Copy-Item -Force (Join-Path $ccmelSrc 'Ccmel\BytecodeWriter.flet') (Join-Path $buildSrc 'Ccmel\BytecodeWriter.flet')
Copy-Item -Force (Join-Path $ccmelSrc 'Host\Numbers.flet') (Join-Path $buildSrc 'Host\Numbers.flet')

# 3. Copy FletLlvm reader + full LLVM IR emitter under Llvm/ namespace (rewriting internal Bytecode.*/Ir.* imports)
$llvmDir = Join-Path $RepoRoot 'Tools\FletLlvm'
New-Item -ItemType Directory -Force -Path (Join-Path $buildSrc 'Llvm\Bytecode'), (Join-Path $buildSrc 'Llvm\Ir') | Out-Null
foreach ($rel in @('Bytecode\ByteSource.flet', 'Bytecode\Module.flet', 'Bytecode\OpCode.flet',
        'Ir\StackEffects.flet', 'Ir\Globals.flet', 'Ir\Constructors.flet', 'Ir\Handlers.flet', 'Ir\Kinds.flet', 'Ir\Frames.flet', 'Ir\FullEmitter.flet', 'Ir\UnitShares.flet', 'Ir\ExternCalls.flet')) {
    $srcPath = Join-Path $llvmDir $rel
    $dstPath = Join-Path $buildSrc ("Llvm\" + $rel)
    $text = [System.IO.File]::ReadAllText($srcPath, [System.Text.UTF8Encoding]::new($false))
    $text = $text -replace 'import Bytecode\.', 'import Llvm.Bytecode.'
    $text = $text -replace 'import Ir\.', 'import Llvm.Ir.'
    [System.IO.File]::WriteAllText($dstPath, $text, [System.Text.UTF8Encoding]::new($false))
}

# 3b. Copy FletJvm's full back end under Jvm/ (assemble.sh says why)
New-Item -ItemType Directory -Force -Path (Join-Path $buildSrc 'Jvm') | Out-Null
foreach ($name in @('Asm', 'ClassFile', 'Code', 'FullBody', 'FullClasses', 'FullEmitter', 'FullFlow', 'FullNatives', 'FullOps', 'FullPlan', 'FullTypes', 'JavaApi', 'JavaTypes', 'RuntimeClasses')) {
    Copy-Item -Force (Join-Path $RepoRoot "Tools\FletJvm\Jvm\$name.flet") (Join-Path $buildSrc "Jvm\$name.flet")
}

# 4. The bytecode machine `frog debug` runs a program on, under Vm/ (rewriting its imports): FletVm without its tiers and
#    its C runtime (Host/Files.flet), which this frog's own sources cannot declare.
$vmDir = Join-Path $RepoRoot 'Tools\FletVm'
$vmFiles = @('Host\Floats.flet', 'Host\Text.flet', 'StandardLibrary\StandardFletModule.flet')
foreach ($folder in @('Bytecode', 'Runtime', 'Debugging')) {
    $vmFiles += Get-ChildItem -Path (Join-Path $vmDir $folder) -Recurse -Filter '*.flet' | ForEach-Object { $_.FullName.Substring($vmDir.Length + 1) }
}
foreach ($rel in $vmFiles) {
    $dstPath = Join-Path $buildSrc ("Vm\" + $rel)
    New-Item -ItemType Directory -Force -Path (Split-Path -Parent $dstPath) | Out-Null
    $text = [System.IO.File]::ReadAllText((Join-Path $vmDir $rel), [System.Text.UTF8Encoding]::new($false))
    $text = $text -creplace '(?m)^import (Bytecode|Runtime|Debugging|Host|StandardLibrary)\.', 'import Vm.$1.'
    [System.IO.File]::WriteAllText($dstPath, $text, [System.Text.UTF8Encoding]::new($false))
}

# 5. Overlay Tools/FrogCliSelfHost/src (replaces Host/Files.flet, Host/FileSystem.flet, project.pad, main.flet, Cli/*)
$cliSrc = Join-Path $PSScriptRoot 'src'
Copy-Item -Recurse -Force (Join-Path $cliSrc '*') $buildSrc

# Remove unused extern-C Bench.flet if copied
$bench = Join-Path $buildSrc 'Bench.flet'
if (Test-Path $bench) { Remove-Item -Force $bench }

# 6. What the frog is built from, in Cli/BuildStamp.flet (as assemble.sh writes it): the SHA-256 of every assembled
#    file but that one and of the runtime sources, and that of Llvm/ alone (the IR writer). The frog's identity for its
#    build cache and its LLVM object cache (Cli/BuildCache.flet), known without reading its own executable.
function Get-FileSums([string]$Base, [string[]]$Paths) {
    $lines = foreach ($path in $Paths) {
        $relative = './' + $path.Substring($Base.Length).TrimStart('\', '/').Replace('\', '/')
        (Get-FileHash -Algorithm SHA256 -LiteralPath $path).Hash.ToLowerInvariant() + '  ' + $relative
    }
    return @($lines | Sort-Object -Property { $_.Substring(66) } -CaseSensitive)
}
function Get-TextSum([string[]]$Lines) {
    $bytes = [System.Text.UTF8Encoding]::new($false).GetBytes(($Lines -join "`n") + "`n")
    $sha = [System.Security.Cryptography.SHA256]::Create()
    return (($sha.ComputeHash($bytes) | ForEach-Object { $_.ToString('x2') }) -join '')
}
$stampFile = Join-Path $buildSrc 'Cli\BuildStamp.flet'
$treeFiles = @(Get-ChildItem -Path $buildSrc -Recurse -File | Where-Object { $_.FullName -ne $stampFile } | ForEach-Object { $_.FullName })
$runtimeFiles = @(Get-ChildItem -Path (Join-Path $RepoRoot 'Froglet\Native'), (Join-Path $RepoRoot 'Tools\FletLlvm\runtime') -File |
    Where-Object { $_.Extension -in @('.c', '.h') } | ForEach-Object { $_.FullName })
$frogStamp = Get-TextSum ((Get-FileSums $buildSrc $treeFiles) + (Get-FileSums $RepoRoot $runtimeFiles))
$llvmFiles = @($treeFiles | Where-Object { $_.StartsWith((Join-Path $buildSrc 'Llvm\')) })
$emitterStamp = Get-TextSum (Get-FileSums $buildSrc $llvmFiles)
$stampText = @(
    '// Written by Tools/FrogCliSelfHost/assemble.ps1: what this frog is built from (see src/Cli/BuildStamp.flet).',
    '',
    'export fun frogSourceStamp(): String {',
    "    return `"$frogStamp`";",
    '}',
    '',
    'export fun emitterSourceStamp(): String {',
    "    return `"$emitterStamp`";",
    '}'
) -join "`n"
[System.IO.File]::WriteAllText($stampFile, $stampText + "`n", [System.Text.UTF8Encoding]::new($false))

$count = (Get-ChildItem -Path $buildSrc -Recurse -Filter '*.flet').Count
Write-Host "Assembled FrogCliSelfHost into $buildSrc ($count .flet files)"
