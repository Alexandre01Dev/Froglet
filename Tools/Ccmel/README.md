# CCMEL: the Froglet compiler written in Froglet

> bootstrap.sh builds CCMEL natively with FROG and runs its emitted bytecode on FLETVM. CCMEL_DRIVER=vm still requires std.fs.exists in FletVm. The old multi-stage driver lives at aa94f6bcfba4. See [native branch instructions](../../HANDOVER-native.md) first.

CCMEL compiles a Froglet program to a `.fletbc` bytecode file (FROGLET_SPEC.md §15.9), and compiles itself. Its front
end and bytecode compiler are Tools/FletSelfHost, the port of the C# compiler to Froglet; this folder adds the file
writer, file access through `std.fs`, the entry point and the bootstrap. DECISIONS.md says why it is built this way.

## Bootstrap

```bash
bash Tools/Ccmel/bootstrap.sh             # stage1 -> stage2 -> stage3 -> stage4, checks the fixed point
bash Tools/Ccmel/bootstrap.sh --quick     # stops at stage3
```

| Stage | What runs | What it writes |
|---|---|---|
| stage0 | the C# compiler (`frog`) | stage1, in memory |
| stage1 | CCMEL compiled by C#, on frog's virtual machine | `build/src/out/stage2.fletbc` |
| stage2 | CCMEL compiled by CCMEL, on FletVm (the VM written in Froglet), native | `stage3.fletbc` |
| stage3 | the same, from stage3 | `stage4.fletbc` |

The script fails unless stage2, stage3 and stage4 are identical byte for byte, then runs `CcmelBootstrapTests`, which
checks that the C# compiler and the C# writer give the same bytes for the same sources.

FletVm runs natively (`frog run --native`), which needs a C compiler. On Windows the script calls `vcvars64.bat` of
the newest Visual Studio itself when `cl`/the SDK headers are not already set up; `--vm vm` runs FletVm on frog's
virtual machine instead (correct, but an interpreter on an interpreter: hours).

## Using CCMEL on any program

CCMEL takes its arguments from the environment (Froglet gives a program no command-line arguments):

```bash
cd Tools/Ccmel/build/src          # assembled by bootstrap.sh
CCMEL_IN=C:/path/to/main.flet CCMEL_OUT=C:/path/to/out.fletbc \
CCMEL_SURFACE=$PWD/host-surface.txt CCMEL_CWD=$PWD frog run --vm main.flet

# or the self-compiled CCMEL, on FletVm:
FLETVM_FILE=out/stage2.fletbc FLETVM_FS=<folder it may use> FLETVM_ENV=CCMEL_ CCMEL_IN=... frog run --native ../../FletVm/main.flet
```

`CCMEL_DUMP=<file>` also writes the module's canonical dump (FletSelfHost's ModuleDump), to compare by eye. The files
CCMEL reads and writes must lie in the folders granted to it: `capability fs "."` of build/src/project.pad under
frog, `FLETVM_FS` under FletVm.

## Files

| File | What |
|---|---|
| `src/main.flet` | the entry point |
| `src/Ccmel/Compiler.flet` | read, compile (FletSelfHost's CompileDriver), write |
| `src/Ccmel/BytecodeWriter.flet`, `src/Ccmel/ByteSink.flet` | the `.fletbc` writer, a port of FletBytecodeWriter.cs |
| `src/Host/Files.flet`, `src/Host/FileSystem.flet` | FletSelfHost's file access, through std.fs and std.env |
| `src/Host/Numbers.flet` | FletSelfHost's number parsing, with an exact decimal-to-double in Froglet |
| `host-surface.txt` | what CCMEL knows of its host; `CcmelHostSurfaceTests` keeps it current |
| `bootstrap.sh` | the bootstrap and the fixed-point check |
