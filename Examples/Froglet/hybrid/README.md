# Hybrid mode and its LLVM tier: examples

Three small programs whose hot functions hybrid mode swaps at run time (`Docs/froglet/hybrid.md`). The
`project.pad` here says `hybrid = llvm`, so `frog run --native` in this folder builds them with the copy-and-patch JIT
and the optional LLVM tier. Each prints one number, the same in every mode:

| Program | What is hot | Prints |
|---|---|---|
| `hot_loop.flet` | `sumOfRemainders(n, k)`: a loop over a remainder by an argument that is always 7 | 8999820 |
| `spring.flet` | `simulate(steps, stiffness, damping)`: a Float loop | -0.08907355884366941 |
| `collatz.flet` | `longest(limit)` calling `steps(n)`: LLVM inlines `steps` into it | 8640 |

## Once: the two helper binaries

Hybrid mode needs FletVm (it writes the JIT program) and the LLVM tier needs FletLlvm (it writes the LLVM IR). Both are
Froglet programs built by `frog`. LLVM itself is loaded at run time: `LLVM-C.dll` (Windows, from the LLVM installer)
or `libLLVM.so` (Linux, `apt install libllvm19` or newer). Nothing links against it, and a program that finds no LLVM
runs without the tier.

```bash
cd Tools/FletVm && frog run --native main.flet        # prints where it built the FletVm binary
cd Tools/FletLlvm && frog run --native main.flet      # same for FletLlvm (it prints usage, that is fine)
export FROGLET_HYBRID_FLETVM=<the FletVm binary>       # on Windows with fletvm_jit.dll and fletvm_tier.dll beside it
export FROGLET_HYBRID_FLETLLVM=<the FletLlvm binary>
```

```powershell
$env:FROGLET_HYBRID_FLETVM = "<the FletVm binary>"
$env:FROGLET_HYBRID_FLETLLVM = "<the FletLlvm binary>"
```

On Windows, clang needs the INCLUDE and LIB of `vcvars64.bat` (run `frog` from a Developer PowerShell).

## Run

From this folder (the `project.pad` turns the tier on):

```bash
frog run --native collatz.flet                                  # 8640
FROGLET_HYBRID_VERBOSE=1 frog run --native collatz.flet         # one #froglet-hybrid line per decision
FROGLET_HYBRID_PROFILE=profile.txt frog run --native collatz.flet && cat profile.txt
```

```powershell
frog run --native collatz.flet
$env:FROGLET_HYBRID_VERBOSE = "1"; frog run --native collatz.flet; Remove-Item Env:FROGLET_HYBRID_VERBOSE
$env:FROGLET_HYBRID_PROFILE = "profile.txt"; frog run --native collatz.flet; Get-Content profile.txt
```

A profile line says where each hooked function ended and what was measured, for example
`longest ... llvm=kept llvm_ns=229221 against_ns=296361 llvm_ms=24.8`: LLVM's code took 229 µs a call against 296 µs
for the code it replaced, and took 24.8 ms to compile in the background. `llvm=rejected` means the C (or the JIT code)
was measured faster and kept; `llvm=refused` means FletLlvm wrote no IR for the function (it uses
something FletLlvm does not compile yet, such as a record or a list), so it stays on the C or the JIT code.

Anywhere else, the same from the command line:

```bash
frog run --native --llvm-jit hot_loop.flet      # hybrid mode with the LLVM tier
frog run --native --hybrid hot_loop.flet        # hybrid mode, copy-and-patch JIT only
frog run --native --llvm hot_loop.flet          # LLVM AOT: FletLlvm's code linked in place of the C, no run-time tier
frog run --native --llvm --llvm-jit hot_loop.flet   # both: LLVM AOT with the run-time tier over it
FROGLET_LLVM_LTO=1 frog run --native --llvm hot_loop.flet   # ThinLTO over the C and FletLlvm's IR
```

## Switches at run time

```bash
FROGLET_HYBRID_LLVM=off   frog run --native spring.flet     # the tier stays out (the JIT still runs)
FROGLET_HYBRID_LLVM=only  frog run --native spring.flet     # LLVM against the C, no copy-and-patch
FROGLET_HYBRID_LLVM=force frog run --native spring.flet     # LLVM wherever it compiles, no trial (parity tests)
FROGLET_HYBRID=off        frog run --native spring.flet     # the C only
```

```powershell
$env:FROGLET_HYBRID_LLVM = "only"; frog run --native spring.flet; Remove-Item Env:FROGLET_HYBRID_LLVM
```

## Parity

`Tools/FletLlvm/scripts/hybrid-parity.sh` builds each program here once with `--llvm-jit` and checks that the VM, the
C only, LLVM forced and the default mode print the same thing, and that LLVM really served a function when forced:

```bash
FROG=frog bash Tools/FletLlvm/scripts/hybrid-parity.sh            # every program of this folder
FROG=frog bash Tools/FletLlvm/scripts/hybrid-parity.sh my.flet    # or the ones named
```
