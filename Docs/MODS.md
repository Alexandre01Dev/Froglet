# Mods

A game written with Froglet can load mods that players download from anyone. A mod is code nobody vouches for,
so the game never runs it as it would its own: a mod arrives as **verified bytecode in a `.fletmod` archive**, it
reaches only the modules the game gives it, and every step from the archive to the first instruction refuses what
it does not expect. This page is the reference for both sides: the game (its policy) and the mod's author
(`frog build --mod`). The design is the entry « Froglet, droits des projets et modding sûr » (05/12/2026) of
DECISIONS.md; FROGLET_SPEC.md §15.5 is the normative summary.

- [What a mod is](#what-a-mod-is)
- [The game: its policy](#the-game-its-policy)
- [The game: describing its API, loading a mod](#the-game-describing-its-api-loading-a-mod)
- [The author: frog build --mod](#the-author-frog-build---mod)
- [What is checked, in order](#what-is-checked-in-order)
- [Runners](#runners)
- [The bytecode file (.fletbc)](#the-bytecode-file-fletbc)
- [The verifier](#the-verifier)
- [Diagnostics](#diagnostics)
- [Not done yet](#not-done-yet)

## What a mod is

A `.fletmod` is a zip archive, written deterministically (sorted entries, fixed dates: the same mod built twice is
the same bytes):

| Entry | What it holds |
|---|---|
| `manifest.json` | format, name, version, author, description, game, game API range, rights, whether the code is stripped, and the size and SHA-256 of `code.fletbc` and of every asset |
| `code.fletbc` | the mod's code, compiled to bytecode (below) |
| `assets/…` | data files: textures, sounds, levels, JSON |
| `signature.json` | optional: an Ed25519 signature over the manifest's digest, made with the author's key |

A mod never carries native code. No `.dll`, `.so`, `.dylib`, `.exe`, `.wasm`, script or second bytecode file is
packed or opened, whatever its name says: files are refused by extension and by their first bytes (`MZ`, ELF,
Mach-O, `\0asm`, `#!`). Code runs as bytecode the game has verified, never as a binary a stranger compiled.

A mod has no ambient authority. Its **rights** are the game modules it calls (`game.world`, `game.ui`); the standard
library (`std`) is always given. Files, the network, the environment, processes and FFI are never given to a mod,
even if a game lists them: a module that stands for a capability is refused by the verifier.

## The game: its policy

The game writes its policy as the `mods` block of its own `project.pad`, and registers `FrogModPolicyDirective`
with its host builder so the compiler accepts it. Every setting is optional; without any, the defaults are safe.

```
project ecole_ace {
    mods {
        game = ecole_ace                 // this game's name
        api = "1.4.0"                    // the version of its mod API
        allow = [game.world, game.ui]    // modules mods may call; std is always allowed
        signatures = required            // off | optional (default) | required
        trust = ["ed25519:4f1c…"]        // keys whose signatures are accepted (none listed: any valid signature)
        server = vm                      // how mods run on each side: vm (default) | wasm | native
        client = vm
        fallback = vm                    // vm (default) | none
        archive = "64MiB"                // the limits below, each by its name
        instructions = 10000000
    }
}
```

A value that is neither a name (words joined by `.` or `-`, as `game.world`) nor a plain number is quoted: a key
id (its `:`), a size with its unit, a duration, a version.

| Setting | Default | Meaning |
|---|---|---|
| `game` | none | A mod built for another game is refused |
| `api` | none | The game's API version: a mod's API range must contain it |
| `allow` | `std` | The game modules a mod may declare and call |
| `signatures` | `optional` | `required`: unsigned mods are refused. `optional`: a signature, if present, must be valid. `off`: signatures are ignored |
| `trust` | none | With keys listed, only their signatures count; `frog key show` prints a key id |
| `server`, `client` | `vm` | `vm`, `wasm` or `native` for each side |
| `fallback` | `vm` | `vm`: a mod the runner cannot take runs on the VM; `none`: it is refused |
| `archive` | 64 MiB | The archive's size |
| `unpacked` | 256 MiB | The sum of the files once unpacked (a zip bomb stops here, read through a bounded stream) |
| `files` | 4096 | The number of entries |
| `code` | 16 MiB | The size of `code.fletbc` |
| `instructions` | 10,000,000 | The budget of a run on the VM |
| `time` | 30s | The longest a run of native code may take (`ms`, `s`, `min`); its process is then ended |
| `memory` | 1 GiB | The memory a native mod's process may take, at least 16 MiB; past it, allocations fail |
| `batch` | 256 | How many calls to game functions that return nothing a native mod queues before it sends them (1 to 65536; below) |

A setting given twice is an error, whichever form gives it (`allow` and `trust` add up), and so is
`signatures = off` with `trust` keys. Sizes accept `KiB`, `MiB` and `GiB`. A game whose manifest is still the
legacy `froglet.fletproj` writes the same settings as lines, the runners and the limits grouped:

```
mods game ecole_ace 1.4.0
mods allow game.world game.ui
mods signatures required
mods trust ed25519:4f1c…
mods run server=vm client=vm fallback=vm
mods limit archive=64MiB unpacked=256MiB files=4096 code=16MiB instructions=10000000
```

Inside the block, such a line is a statement whose words holding `=` are quoted (`mods run "server=native"`).
In code: `FrogModPolicy.Parse(text, out errors)` reads either format (a whole block manifest, whose errors it returns
with the safe defaults), or `FrogModPolicy.Default`.

## The game: describing its API, loading a mod

A mod's author does not have the game. The game exports a description of the modules it gives mods:

```csharp
byte[] description = FrogModApi.Export(gameHost, "ecole_ace", "1.4.0", ["game.world", "game.ui"]);
File.WriteAllBytes("ecole_ace-api.json", description);   // shipped with the game's modding kit
```

It holds each function's signature and documentation, the types with their members and constructors, and the
events: what the author compiles against. `FrogModApi.Read(bytes).StubModules()` turns it back into modules with
the same signatures, whose functions fail with `FLET6028` if called: they type-check, they do not run.

Loading is one call; it throws `FrogModException` (with `Code`) at the first refusal:

```csharp
FrogLoadedMod mod = FrogModLoader.Load(File.ReadAllBytes(path), policy, gameHost);
using FletVirtualMachine vm = new(mod.Module, gameHost);
vm.Execute(new FletExecutionOptions { InstructionBudget = policy.InstructionBudget });
```

`mod.Manifest`, `mod.Assets` (by path under `assets/`), `mod.Digest` and `mod.SignedBy` (the key id, or null) are
what the game shows the player before enabling it.

## The author: frog build --mod

The mod is a Froglet project. Besides `name`, `version` and `author`, its manifest says which game it is for:

```
project trees {
    version = "1.2.0"
    authors = ["Frog Author"]
    include std
    startup = "main.flet"
    mod {
        game = ecole_ace                 // the game
        versions = "^1.4"                // the versions of its API this mod works with (default: any)
        api = "ecole_ace-api.json"       // the description the game exported
        assets = "assets"                // the data folder (default: 'assets', if it exists)
    }
}
```

A legacy `froglet.fletproj` says it in lines: `mod game ecole_ace ^1.4`, `mod api ecole_ace-api.json`,
`mod assets assets` (`mod versions ^1.4` also works). Each setting is said once.

```
frog build --mod [--strip] [--no-sign] [--key file] [-o folder]
```

The build compiles the startup file against the standard library and the game's description only (no files,
network or processes: an `include std.fs` does not compile), runs the verifier the game will run, writes the
bytecode (`--strip` leaves out the sources and the debug information), packs the assets and signs with
`~/.frog/keys/default.ed25519`, `FROG_SIGNING_KEY` or `--key` (`frog key generate` makes one). The rights are
computed from the code. It writes `build/<name>-<version>.fletmod` and prints its size, its rights and its signer.

## What is checked, in order

`FrogModLoader.Load` refuses at the first of these that fails:

1. **The archive** (`FLET6021`): size, number of entries and unpacked bytes within the policy's limits; every name
   relative, with `/` only, no `..` or `.` part, no `\`, `:`, control character, Windows device name, trailing dot or
   space, at most 240 characters; no two names that differ only by case; only `manifest.json`, `code.fletbc`,
   `signature.json` and files under `assets/`.
2. **Native files** (`FLET6022`), by extension and by magic bytes, as above.
3. **The manifest** (`FLET6025`): strict JSON, no unknown field, the format this loader reads, a valid name and
   version, and written exactly as `frog build --mod` writes it (it is re-serialized and compared byte for byte, so
   the signed digest has one spelling).
4. **Digests** (`FLET6023`): every file's size and SHA-256 as the manifest lists them; no unlisted asset, none
   missing.
5. **The signature** (`FLET6024`), as the policy asks: over `fletmod-sig-v1`, the name, the version and the
   manifest's digest, so a signature cannot be moved to another mod or version.
6. **The game** (`FLET6026`): the mod's game is this game, and this game's API version is in the mod's range.
7. **The bytecode** (`FLET6001`-`FLET6003`): read against the game's host; every native it calls is bound by
   qualified name, and a name the game does not have is refused.
8. **Rights** (`FLET6027`): every module the code calls, other than `std`, is declared in the manifest, and every
   declared right is one the policy allows.
9. **The verifier** (`FLET6010`-`FLET6012`), below.

## Runners

`FrogModRunners.RunAsync(mod, gameHost, policy, side, options)` (Froglet.Packages.Native) runs a loaded mod's
top-level code on the runner the policy names for the server or the client (`server`, `client`):

- **`vm`** (default): the bytecode VM, stopped past `instructions` (`FLET5001`).
- **`native`**: the game compiles the verified bytecode itself, through the C backend, with the C compiler it finds
  (`FROGLET_CC`, `CC`, then clang, gcc, cc). The mod's author never supplies a binary. The build is cached under
  `~/.frog/cache/mods/<key>`. The key covers the mod's digest, the compiler and its `--version`, the target, the
  flags, the runtime and the generated C, so a new compiler or a new Froglet rebuilds. It is compiled with
  `-ffp-contract=off -fno-fast-math`: no fused multiply-add, so the floats are the VM's. It runs as a separate,
  confined process (below) with no input, in an empty folder, with an empty environment. It is ended after
  `limit time=` (`FLET6030`). Its printed output goes to `options.Output`, and a Froglet error comes back with its
  code, as on the VM.
- **`wasm`**: not available yet. The route chosen is the native one with another target: the same C built by clang
  for `wasm32-wasi` against wasi-sdk's sysroot, run by **wasmtime**, with fuel as the budget and no folder, variable
  or socket granted. Froglet's web backend emits JavaScript, not WebAssembly. Web/FrogletWasmRoute2 measured this
  C-to-wasm route with Emscripten: as fast as native code on its kernels (2.7 µs an iteration against 3.1 µs on
  `calls`).

When the runner a side asks for cannot take a mod, the mod runs on the VM if the line says `fallback=vm` (the
default), and `FrogModRunResult.FallbackReason` says why. That happens when the C backend does not compile the mod,
when there is no compiler, when the build fails, or for WebAssembly today. With `fallback=none`, the mod is refused
(`FLET6029`). A mod that fails *while running* is never run a second time on another runner, so nothing it did is
done twice.

The VM and native code give the same output and the same error codes. A test checks this on the corpus programs
that the C backend compiles, run as mods, and on mods that call the game.

### Game functions from native code

A native mod calls the game's functions through its process's pipes (`FletCCompiler.HostCalls`, on for mods): a
host function the C backend has no C implementation of becomes a call by name, which the runner
(`FrogModHostChannel`) runs on the game's host (`FletHost.InvokeFunction`), one at a time and in order, and answers.
Only null, `Bool`, `Int`, `Float` and `String` cross, as arguments and as results, so a value arrives exactly as it
left: a string travels as its UTF-16 code units. A mod that passes or expects anything else (a list, an object, a
callback) is not compiled natively and runs on the VM (`FLETC1502`, under the fallback rule above).

A call whose result the mod uses waits for the game. A call to a function that returns nothing is queued, and the
queue goes in one write, at `limit batch=` calls or 64 KiB, before a call that returns a value, before a `print`
and at the end; the mod then waits for the game to have run them. When a queued call fails, the game runs none of
the calls queued after it, and the mod stops with the game's error, where it would have stopped on the VM: same
code, same message, same output. The one difference: the mod learns of that error when the queue is sent, so a mod
that *catches* errors from game functions that return nothing may run a few instructions of pure computation past
the failing call before its handler. `limit batch=1` sends every call at once, as the VM makes it.
`FrogModRunResult.GameCalls` and `RoundTrips` count the calls and the waits.

The mod's printed lines and its calls are each in order; the runner hands the printed text to `options.Output`
when the mod ends.

The protocol, on the mod's standard error (frames) and input (replies), is documented on `FrogModRunners.HostSource`.
The runner ends a process whose frames break it (`FLET9001`). Only modules the mod declared reach the game, as on the
VM: the verifier refused the others before any C was emitted.

### Confinement of native mods

The C that runs is the game's own translation of verified bytecode, so a mod cannot write a system call. The
process is confined anyway, so that a defect in the C backend or its runtime does not hand a mod the game's
rights. `limit memory=` (default 1 GiB, at least 16 MiB) bounds its memory on every system.

| System | How | What the process can still do |
|---|---|---|
| Linux | The process confines itself before the mod's first instruction: `RLIMIT_AS`, no child process (`RLIMIT_NPROC` 0), no new privileges, Landlock (when the kernel has it) handling every filesystem access and allowing none, then a seccomp filter that allows only a computation's system calls (write, read from standard input only, memory, futex, signal return, clock, random bytes, fstat, close, lseek, exit) and fails every other with `EPERM`. A call through another ABI kills it; on an architecture other than x86-64 and arm64 it refuses to run. | compute, allocate within the limit, write to its standard output and error, read the game's replies |
| Windows | A process cannot take its rights away there, so the runner starts it confined (`FrogModWindowsSandbox`): an AppContainer `Froglet.Mods` with no capability, a job object (one process, the memory limit, ended with the runner's handle, no clipboard or desktop access), child processes refused by the creation policy too, no console, only the three pipe handles inherited. The process is created suspended and put in the job before it runs. It checks that it is in an AppContainer and in a job, and refuses to run otherwise. The first start creates the container's profile for the user (`%LOCALAPPDATA%\Packages\froglet.mods`). | the same, plus reading what every AppContainer may read (the system's DLLs) and writing into the container's own folder |
| macOS | The process confines itself: `RLIMIT_AS`, then the system sandbox's pure-computation profile. Written, not yet run on a Mac. | compute, allocate, write to its output |
| other | The process refuses to run. | nothing |

A process that cannot be confined runs nothing and the mod fails with `FLET6031`; it is not run again on the VM.
Tests check every row they can on the machine that runs them, each against a witness: the same probe program, run
unconfined, opens the file, creates one, connects to a socket listening on loopback, starts a process and
allocates 256 MiB; confined (64 MiB) it does none of these, and still allocates 1 MiB.

Mods on the VM run inside the game's process, under the VM's instruction budget.

## The bytecode file (.fletbc)

`FletBytecodeFile.Write(module, host, options)` and `Read(bytes, host)` (FROGLET_SPEC.md §15.5.1). A file starts with
`FLBC`, a major and a minor format version (1.0 today) and flags, then tagged sections. Every opcode, value kind and
unit has a frozen tag of its own, so reordering an enum in the compiler never changes the format. A reader refuses
a later major version (`FLET6002`), reads a later minor one, skips an unknown optional section (tag bit `0x80`) and
refuses an unknown required one. Natives are written by qualified name and bound when read, so the file does not
depend on the order in which a host registers its modules. Every count is checked against the bytes left, integers
are canonical LEB128, strings strict UTF-8, spans within their source. `extern` functions cannot be written
(`FLET6004`). With `Strip`, sources, spans and debug information are left out; paths are made relative to
`SourceRoot`, and a path outside it keeps only its file name.

## The verifier

`FletBytecodeVerifier.Verify(module, host, allowedModules)` checks bytecode nobody vouches for before it runs, so
the VM can trust what it executes (FROGLET_SPEC.md §15.5.2). It reports up to 32 errors.

- **Tables** (`FLET6010`): ids equal to their positions; entry points strictly increasing and inside the code;
  locals at least the parameters; captures, exported slots, base classes, static fields, constructors, methods and
  event handlers all in range and of the right kind; constants of the kinds the compiler emits; no `extern`.
- **Code** (`FLET6011`), for the module's initializer and each function separately: the stack depth at every
  instruction is the same along every path, never below the frame and at most 65,536; every jump and every catch
  handler lands inside its own function; no path runs off the end; `Halt` only ends the initializer, `Return` and
  locals only in functions; a direct call passes as many arguments as its callee takes; a native call is within the
  native's argument counts; closures capture what exists; collections, errors and futures are built with valid
  operands. Unreachable instructions are checked too.
- **Imports** (`FLET6012`): a native's module must be allowed, and a module that stands for a capability (`std.fs`,
  `std.env`, `http`…) is refused whatever the list says.

Fuzzing in the tests: thousands of random corruptions of real programs' bytecode and random opcode replacements;
each is refused, or runs within its instruction budget without taking the host down.

## Diagnostics

| Code | Where | Meaning |
|---|---|---|
| FLET6001 | `.fletbc` | malformed: truncated, a count past the end, non-canonical integer, invalid UTF-8, bad section order, out-of-range index or span |
| FLET6002 | `.fletbc` | a format major version this reader does not read |
| FLET6003 | `.fletbc` | a native the host does not have, or of another kind (global or function) |
| FLET6004 | `.fletbc` | cannot be written: the module declares an `extern` function |
| FLET6010 | verifier | a table is inconsistent |
| FLET6011 | verifier | the code is not well formed |
| FLET6012 | verifier | a native call to a module mods may not call |
| FLET6020 | policy | a `mods` setting of the game, or a `mod` setting of a mod's manifest, is not understood |
| FLET6021 | archive | size, entries, names or layout |
| FLET6022 | archive | a native binary or a program |
| FLET6023 | archive | a file's size or digest differs from the manifest, or a file is unlisted or missing |
| FLET6024 | archive | the signature is missing, invalid or from an untrusted key |
| FLET6025 | archive | the manifest is invalid |
| FLET6026 | loader | another game, or an API version outside the mod's range |
| FLET6027 | loader | an undeclared right, or a right the game does not give |
| FLET6028 | API stub | a game function called outside the game |
| FLET6029 | runners | the runner the game asks for cannot take the mod, and `fallback=none` |
| FLET6030 | runners | a native mod ran past `limit time=` and was ended |
| FLET6031 | runners | the system refused to confine a native mod's process, so it ran nothing |

`frog explain FLET6011` explains each family.

## Not done yet

- **WebAssembly**, as described under [Runners](#runners).
- **Richer values across the pipe.** Lists, maps, objects and callbacks between a native mod and the game; a mod
  that exchanges them runs on the VM.
- **Confinement on macOS** is written but has not run on a Mac yet.
- **VM mods out of the game's process.** A native mod runs in its own confined process and reaches the game through
  a pipe with batched calls; a mod on the VM still shares the game's process, under its instruction budget. A VM
  host process (the .NET runtime) needs a wider confinement than the native one: its runtime files must stay
  readable.
- The API description does not carry native globals or supertypes yet.
