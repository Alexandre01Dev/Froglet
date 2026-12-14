# Assembles the unified pure-Froglet CLI source tree in Tools/FrogCliSelfHost/build/src
# by combining Tools/FletSelfHost, Tools/Ccmel/src/Ccmel, Tools/FletLlvm (under Llvm/), and Tools/FrogCliSelfHost/src.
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

# 2. Copy Ccmel bytecode writer & pure-Froglet Host/Numbers.flet
$ccmelSrc = Join-Path $RepoRoot 'Tools\Ccmel\src'
New-Item -ItemType Directory -Force -Path (Join-Path $buildSrc 'Ccmel') | Out-Null
Copy-Item -Force (Join-Path $ccmelSrc 'Ccmel\ByteSink.flet') (Join-Path $buildSrc 'Ccmel\ByteSink.flet')
Copy-Item -Force (Join-Path $ccmelSrc 'Ccmel\BytecodeWriter.flet') (Join-Path $buildSrc 'Ccmel\BytecodeWriter.flet')
Copy-Item -Force (Join-Path $ccmelSrc 'Host\Numbers.flet') (Join-Path $buildSrc 'Host\Numbers.flet')

# 3. Copy FletLlvm reader + full LLVM IR emitter under Llvm/ namespace (rewriting internal Bytecode.*/Ir.* imports)
$llvmDir = Join-Path $RepoRoot 'Tools\FletLlvm'
New-Item -ItemType Directory -Force -Path (Join-Path $buildSrc 'Llvm\Bytecode'), (Join-Path $buildSrc 'Llvm\Ir') | Out-Null
foreach ($rel in @('Bytecode\ByteSource.flet', 'Bytecode\Module.flet', 'Bytecode\OpCode.flet', 'Ir\FullEmitter.flet')) {
    $srcPath = Join-Path $llvmDir $rel
    $dstPath = Join-Path $buildSrc ("Llvm\" + $rel)
    $text = [System.IO.File]::ReadAllText($srcPath, [System.Text.UTF8Encoding]::new($false))
    $text = $text -replace 'import Bytecode\.', 'import Llvm.Bytecode.'
    $text = $text -replace 'import Ir\.', 'import Llvm.Ir.'
    [System.IO.File]::WriteAllText($dstPath, $text, [System.Text.UTF8Encoding]::new($false))
}

# 4. Overlay Tools/FrogCliSelfHost/src (replaces Host/Files.flet, Host/FileSystem.flet, project.pad, main.flet, Cli/*)
$cliSrc = Join-Path $PSScriptRoot 'src'
Copy-Item -Recurse -Force (Join-Path $cliSrc '*') $buildSrc

# Remove unused extern-C Bench.flet if copied
$bench = Join-Path $buildSrc 'Bench.flet'
if (Test-Path $bench) { Remove-Item -Force $bench }

$count = (Get-ChildItem -Path $buildSrc -Recurse -Filter '*.flet').Count
Write-Host "Assembled FrogCliSelfHost into $buildSrc ($count .flet files)"
