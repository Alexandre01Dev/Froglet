# Froglet across platforms

One Froglet code base builds for Windows, macOS, Linux, Android, iOS and the web. Code that differs from one system to
another is written next to the code that does not, and **every compilation checks the program of every platform the
project targets**: a missing Linux implementation is an error on a Windows machine, before anyone builds for Linux.
The contract is FROGLET_SPEC.md §15.4; the reasons and the plan are in `docs/PLATFORMS-DESIGN.md`.

The examples below run natively (`frog run`), on the `native` surface a browser does not run; their outputs are a
Linux machine's.

## Project-defined platforms and variants

The self-hosted `frog` accepts named catalogues in a project block. A platform describes the environment in
which the program runs. A variant selects a build of the same program, such as a development or production edition.
Both are compile-time choices. The UI form factor stays a runtime choice.

```froglet
project tickets {
    include std
    import std.platforms
    platform counter extends android
    platform display extends android
    family kiosks = [counter, display]
    variant dev
    variant prod
    platforms desktop, mobile, kiosks
    files {
        kiosks = ["devices/{module}.flet"]
        dev = ["tools/Mock_{module}.flet"]
        counter + dev = ["bench/Simulated_{module}.flet"]
    }
}
```

- `import std.platforms` makes the OS names and families in the table below available. Select a subset with
  `import std.platforms.{desktop, apple, mobile}`. A family brings its concrete members with it.
- `platforms` lists the platforms that ship. A base can be available for inheritance without being shipped.
  Deriving from Android keeps the Android toolchain, runtime and system capabilities. A web environment may
  declare `platform kiosk { target = web }`. Defining a name alone cannot provide a new toolchain.
- `frog check --platform kiosks --variant dev` checks both children. An explicit concrete platform checks
  just that program. Without `--platform`, the current system is primary and other listed platforms are checked too.
- `frog run --variant dev` and `frog build --variant prod` select one edition. Omit the option for the common
  program. `--dev` still requests faster compilation and can be used with any variant. A native executable
  requires a matching host. To check a different OS, use `check` or `build --bytecode`.
- Use `@platform(counter)`, `@variant(dev)` or both on a declaration. Use `when variant { dev => 1, _ => 0 }`
  and `when platform` for expressions and statements. A branch or declaration for another selection is left out.

### Several programs in one project

A role identifies the program to compile. It can run on different systems and in different editions.
The names below belong to this example. The compiler supplies none of them.

```froglet
project notes {
    include std
    import std.platforms
    role client { annotation = true }
    role server { annotation = true }
    role worker
    family backend = [server, worker]
    variant dev
    variant prod
    sources = "src"
    entrypoints {
        server = "src/service.flet"
        client = "src/page.fletx"
        worker = "src/sync.flet"
    }
    files {
        backend = ["jobs/{module}.flet"]
        server + dev = ["debug/Host_{module}.flet"]
        linux + server + prod = ["deploy/{module}.flet"]
    }
    library system { backend = [jobs.queue] }
}
```

```sh
frog check --role server --platform linux --variant prod
frog build --role client --platform web --variant prod -o web
frog run --role worker --variant dev
frog test --role server --variant dev tests/server
```

A role can use a project startup or an explicit source path when no role entry is configured. A configured
entry can be shared by listing the same path under several roles. No role is selected implicitly. Only a
concrete role is a valid command-line choice. `frog test` runs the specified tests for the chosen role.

A header such as `role backend` restricts the whole file. In a shared file, mark individual imports,
functions, variables, classes, interfaces, enums, newtypes or records. Use a separate line for each shorthand.

```froglet
@server
include std.http;

@role(backend)
class Queue { }

@server
fun escape(text: String): String { return escapeHtml(text); }

fun isPage(): Bool {
    return when role { client => true, _ => false };
}
```

Only `role server { annotation = true }` or a catalogue declaring it enables `@server`. A regular `role server`
uses `@role(server)`. A declaration visible only to another role cannot be called. An import of a restricted
file, even through a common module, fails. A role controls compilation, never network access or permissions.

A library can publish `roles.pad` with role declarations and additive library rules. An application can write
`import lilyframe.roles` for the whole catalogue of a direct `lilyframe` dependency, or
`import lilyframe.roles.{server}` for just the definition. A project may choose its own bindings in either case.

### Let a library choose a prefix

A package can supply syntax separately from its role catalogue, as ECS supplies its own declarations.
With LilyFrame as a direct dependency, add these entries to the project.

```froglet
import lilyframe.roles
extensions = ["package:lilyframe"]
features { lilyframe.server = [] }
```

Activate the feature in the module where it is used. A name such as `server` remains usable for a variable.

```froglet
use lilyframe.server;
server class Cache { }
export server fun fresh(): Cache { return Cache(); }
```

A library author can use any non-reserved keyword, independently of the role's name.
This syntax entry in a declarative feature maps `background fun` to `@role(worker)`.

```json
{
  "id": "job", "category": "modifier", "contexts": ["topLevel"],
  "pattern": [{"kind": "keyword", "text": "background"}],
  "lowering": {"role": "worker"}
}
```

### Rule selection

Rules accept all three axes in any order. More axes win. Among rules of equal length, role takes priority,
then variant, then platform. A more specific role wins when both rules name a role. Overlapping families
without a more specific winner are ambiguous. Library additions accumulate across all matches.

### Choosing a source module

For `include reader;` on `counter + dev`, the example checks `bench/Simulated_reader.flet`, then
`tools/Mock_reader.flet`, then `devices/reader.flet`, then `reader.flet`. Paths start at the project's source root.
A pattern contains one `{module}` placeholder. A dotted name such as `ui.reader` becomes `ui/reader`.
For a completely unrelated path, add `module reader { ios = "Kit/Scanner.flet" }`. This exact mapping
replaces that selector's patterns for this module. The named file must exist.

A combined selector wins over the variant alone, then the platform alone, then the common implementation.
Within a level, a smaller set of platforms wins over a broader set. If two files match at the same specificity,
or their families overlap without one containing the other, `FLET4128` names both. A replacement must provide
the public signatures of the common module.

A selected source starts with a matching header. For the counter's development file, write these two lines before
the imports and declarations.

```froglet
platform counter
variant dev
```

A family file starts with its family, for example `platform kiosks`. A common file needs no header.
`requireHeader = false` allows omitted headers. A conflicting header is always an error.
In projects using these declarations, only the configured paths select source modules. Older projects that use
none of the new settings keep the legacy filename conventions described below.

### Sharing library modules

```froglet
project app {
    include std
    import std.platforms
    variant dev
    libraries {
        mobile = [lilyframe.mobile]
        ios = [lilyframe.ios]
    }
    library lilyframe {
        dev = [tools.inspector]
        ios + dev = [tools.deviceLog]
    }
}
```

`include lilyframe as ui;` binds the common public exports and every matching addition to `ui`.
An iOS development build includes all four additions. An Android build without a variant includes the
mobile addition alone. A module is added once. A duplicate public name is an error. The bindings also work
without a common file if a matching module supplies the API. They do not install dependencies or alter permissions.

Move shared library rules and definitions to a `project { … }` block in `devices/platforms.pad`.
`import devices.platforms` reads that catalogue relative to the project root. For a direct dependency,
`import acme.widgets.platforms` reads `platforms.pad` at the root of `acme.widgets`. A selective import
such as `import devices.platforms.{kiosks}` takes the named definitions and their prerequisites, without library
bindings. A local `library ui { ios = [my.adapter] }` replaces the catalogue's iOS binding for `ui` only.
An empty list disables that binding. The package can keep its own file names. Source headers and platform
restrictions continue to apply.

Try the [ticket reader](../../Examples/Froglet/pad-platforms/project.pad) with `frog run --variant dev`
and `frog run --variant prod`, then `frog check --platform counter --variant dev`.


## The platforms and their families

| Name | Stands for |
|---|---|
| `windows`, `macos`, `linux`, `android`, `ios`, `web` | itself |
| `desktop` | windows, macos, linux |
| `mobile` | android, ios (their tablets included) |
| `apple` | macos, ios |
| `unix` | linux, macos, android, ios (android is not linux) |
| `native` | every platform but web |

A project lists what it ships on in `project.pad`: `platforms desktop mobile`. Without that line it targets the
platform it is compiled for, and code for the others is reported as untargeted (FLET4110) and not checked.

**The most precise wins.** Where several declarations or files cover a platform, the one whose name stands for the
fewest platforms, as a strict part of the others', is chosen: `ios` before `apple`, `apple` before `unix`, `unix`
before `native`. Two names that cover a platform and neither of which is part of the other — `apple` and `mobile` on
iOS, `desktop` and `unix` on Linux — are ambiguous (FLET4128): add a declaration for the platform itself.

## Choosing per platform

Three ways, from the largest to the smallest:

- **A file per platform or family**: `camera.flet` beside `camera.ios.flet`, `camera.apple.flet` or
  `camera.unix.flet`. The most precise file stands for the module; `camera.flet` is its contract, which the others
  export too.
- **A declaration per platform**: `@platform(...)` before a function, an extern, a variable or a type; an
  `abstract fun` declares the contract its variants implement, and a missing variant is FLET4122.
- **An arm per platform**, inside any code: `when platform { … }`, whose arms never overlap.

```froglet run surface=native
fun greeting(): String { return "hello" }

@platform(unix)
fun greeting(): String { return "hello from unix" }

@platform(apple)
fun greeting(): String { return "hello from an Apple system" }

print(greeting())
```

```output
hello from unix
```

```froglet run surface=native
var kernel = when platform {
    apple => "XNU"
    linux, android => "Linux"
    windows => "NT"
    web => "a browser's"
}
print(kernel)
```

```output
Linux
```

## Calling the system natively

As Kotlin's cinterop, Froglet calls each system's C API through `extern`, and `@platform` says which declaration
belongs to which system: one Froglet function, bound to Win32 on `windows`, to Apple's Mach on `apple`, to the C library
on the other `unix` systems.

```flet
export abstract fun ticks(): Int

@platform(windows)
extern "kernel32" fun GetTickCount64(): UInt64
@platform(apple)
extern "c" fun mach_absolute_time(): UInt64
@platform(unix)
extern "c" fun clock(): Int64

@platform(windows)
export fun ticks(): Int { return Int(GetTickCount64()) }
@platform(apple)
export fun ticks(): Int { return Int(mach_absolute_time()) }
@platform(unix)
export fun ticks(): Int { return Int(clock()) }
```

The project lists the libraries (`native kernel32`, `native c`); `c` is the system's C library (libSystem on Apple
systems). A library is loaded when one of its functions is first called, so the Windows declarations cost nothing on
Linux.

**The system's commands** go through `std.process`, which starts a program without a shell — each argument reaches it
as one argument — and bounds its time and output (FLET3005 past them). It stands for the `process` capability: the
project requests it with `capability process`, and `include std.process` without that line is FLET4202; a package
declares it in its `capabilities` line and the project grants it. It exists on Windows, macOS, Linux and Android: iOS
and the web start no other program.

```flet
include std.process as process;

export fun systemName(): String {
    return when platform {
        windows => process.output("cmd", ["/c", "ver"]).trim()
        macos => process.output("sw_vers", ["-productName"]).trim()
        linux, android => process.output("uname", ["-s"]).trim()
        ios => "iOS"
    }
}
```

`Examples/FrogletPlatforms/` is the complete project, with runnable examples in its README:
- native APIs and commands;
- the position asked through `std.permissions`;
- the lines `frog build --print-native-files` writes into `Info.plist` and `AndroidManifest.xml`.

**Kotlin and Swift.** A pack's android code may be Kotlin and its apple code Swift: `extern
"kotlin:dev.froglet.haptics.FrogletHaptics" fun kotlinVibrate(milliseconds: Int32): Bool as "vibrate"` calls the
static Kotlin method, `extern "swift:FrogletHaptics" fun …` the static Swift function, and Froglet generates the glue
(JNI on android, `@_cdecl` shims on Apple systems): `frog build --lib --target android` compiles it into the library and
writes it under `bindings/`. Bool, the Int and Float types and String cross for now. The glue calls the function on
the thread that called Froglet: a Swift function may throw, but is neither `async` nor `@MainActor` (it reaches the
main actor itself, `Task { @MainActor in … }`).

On android, two files under `bindings/` fail the application's own build where the glue would fail at load:
- `FrogletBindingsCheck.kt`, when a function does not have the extern's types;
- `FrogletBindingsStaticCheck.java`, when a function is not static (`@JvmStatic` missing).

Two examples show this:
- `Examples/FrogletMobileHaptics/` is one haptics contract with its Kotlin and Swift implementations.
- `Examples/FrogletForeignGlue/` is one library whose shared Froglet code calls a JVM class on android and a Swift type
  on iOS. It runs on a desktop machine, and the tests check what it prints: an exception thrown in the platform's code
  reaches Froglet as FLET3106.

## What the application asks of the system

A `capability` line requests what the system must allow: `capability camera "Photograph the pages you keep."`. The
compiler deduces what is needed from what the code uses: a module that reaches the camera, the position or the
system's programs needs its line (FLET4202, with the line to write), and a line nothing uses is a warning (FLET4203).
`frog build --target ios --print-native-files` writes what each system reads from them — `Info.plist`, entitlements,
`AndroidManifest.xml`, a Windows manifest, a Flatpak manifest — under `.frog/build/<platform>/`.

## Planned

Decided on 2026-12-03 and described in FROGLET_SPEC.md §15.4.14 and `docs/PLATFORMS-DESIGN.md` §11-13, not built yet:

- **Device components** come with Froglet — `Camera`, `Location`, `Notifications`, `FilePicker`, `Share`,
  `Biometrics` — and are used by their name, in code or in a `.fletx` page (`<Camera facing="back" onPhoto={save}/>`),
  with nothing to install. Their per-system implementations are internal.
- **Platform packs** bring a platform: `frog add lily-mp-ios` adds `ios` to `platforms` with every iOS
  implementation, the generator of its files and what LilyFrame's iOS host needs. `lily-mp-mobile` holds the
  contracts common to iOS and Android, which `lily-mp-ios` and `lily-mp-android` implement.
- **Federated packages**, an option for third-party libraries: an interface package declares the contract, and
  implementation packages implement it for some platforms or families, a default chosen per platform.
