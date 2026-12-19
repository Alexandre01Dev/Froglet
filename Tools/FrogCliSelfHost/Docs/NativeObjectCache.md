# Incremental native builds in the self-hosted Frog CLI

From `Tools/FrogCliSelfHost` in PowerShell 7 on Windows, rebuild the CLI with
an existing Stage 1 executable and Clang installed. Use a separate output
file so the bootstrap compiler stays available.

```powershell
$env:FROG_REPO_ROOT = (Resolve-Path ../..).Path
./assemble.ps1
./build/frog-stage1.exe build --native --dev --entry main -o ./build/frog-incremental.exe ./build/src/main.flet
$frog = (Resolve-Path ./build/frog-incremental.exe).Path
& $frog build --native --dev --verbose --chunks 1 --entry report -o ./build/report.exe ./examples/report.flet
& $frog build --native --dev --verbose --chunks 1 --entry report -o ./build/report.exe ./examples/report.flet
./build/report.exe
$LASTEXITCODE
./tests/NativeObjectCache.ps1 -Frog $frog
```

The second build should report `reused 4 of 4 LLVM objects`. The sample
deliberately writes `42` to stdout, writes `partial report` to stderr and
returns status 7. The test script uses a temporary home for its cache.

Native builds, runs, tests and C ABI libraries still generate LLVM IR and
link the final output. Individual units skip Clang compilation when the
object exists, the previous IR matches the new IR and the saved compiler
version and compile command match. Switching optimization levels or
changing an entry point can invalidate objects. A failed batch leaves
rebuilt units unmarked for reuse. A compiler that cannot report its
version disables reuse.

The executable cache lives under `~/.frog/cache/selfhost-rt`. Libraries
keep their units in `.work` in the output directory and recompile the C
bridge. Delete the relevant `.o.key` files to force an IR rebuild after
changing implicit compiler settings. This mechanism assumes a single
writer per build directory. The C runtime objects are cached apart, each
named from its sources, flags and clang, shared by --dev and release
builds (../README.md).
