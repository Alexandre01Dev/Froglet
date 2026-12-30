# Export an application

Start in `Examples/Froglet/export-demo/app`. This project imports `demo.math` from a sibling directory. The native executable includes the imported Froglet code. Run the following in a fresh copy.

```sh
frog install
frog export --list
frog export
frog export portable
frog export archive
```

Run `build/exports/default/answer` on macOS or Linux, or `build\exports\default\answer.exe` on Windows. The result is `42`. You can move this program away from the project. It needs no Froglet installation. It still expects a compatible operating system and CPU.

## Choose a profile

`project.pad` is the source of the startup file, dependencies, project version and app settings. Put `export.json` beside it. Each key names a profile. No config file is necessary for a default folder export.

```json
{
  "default": { "format": "single", "name": "answer" },
  "portable": { "format": "folder", "resources": ["assets"] },
  "archive": { "format": "zip", "resources": ["assets"] },
  "mac": { "format": "dmg", "entry": "showAnswer", "resources": ["assets"] },
  "windows": { "format": "setup", "resources": ["assets"] }
}
```

Use `frog export mac --format app -o build/preview` to override one profile. Each export needs a new directory. A failed operation may leave a partial directory. Only a final `Exported` line and a zero exit status indicate success.

- `name` sets the executable name. `--name` takes precedence. The default comes from the app title or project name. Use plain letters, numbers, spaces, dots, underscores or hyphens.
- `version` overrides the project version for packaging. Use a numeric version such as `1.2.0`. `id` is the macOS bundle identifier. Use a reverse domain name such as `org.example.answer`.
- `entry` names a startup function. Top-level code still runs first. `platform`, `role` and `variant` select project settings for this machine. A platform selection does not provide a cross-compiler.
- `strip` removes native symbols when set to `true`. `pgoUse` selects a project-relative native profile. Do not distribute raw training data.
- `resources` lists project-relative files or directories. A resource keeps its path in a folder export or inside `Contents/Resources` in a Mac application. A working directory can be anywhere. Resolve resources relative to the installed program.
- `libraries` lists extra native library files to put beside the program, for example an additional runtime required by another dependency. Libraries explicitly placed by the project's native declarations are copied when used. Verify transitive dependencies separately. Prefer the normal `native` manifest declaration for any library called directly from Froglet.

## Choose what the user receives

| Format | Product |
|---|---|
| `single` | A native program. Requests for external resources and separately placed native libraries are rejected. |
| `folder` | The `payload` directory with the program, its native libraries and selected resources. |
| `zip` | A ZIP of that directory for the current machine. Unix hosts need `zip`. Windows uses `tar.exe`. |
| `app` | A macOS application with its own bundle identifier and an ad hoc local signature. |
| `dmg` | A verified compressed disk image with the app and a link to Applications. Use a square PNG or ICNS for `icon`. |
| `setup` | On Windows with NSIS installed, a per-user Setup.exe with a directory picker, Start menu shortcut and uninstaller. An ICO file customizes the installer icon. |

On macOS run `frog export mac`. Open the image, drag Quick Answer to Applications, then launch it. The example uses a macOS dialog only when `showAnswer` is the entry point. Ad hoc signing is for local testing. Distribution outside your machine requires your own signing and notarization workflow.

On Windows install NSIS and put `makensis.exe` on PATH, then run `frog export windows`. The installer and the application are separate executables. The uninstaller removes the files in the exported list. Sign the release separately.

## Optimize a native program using a recorded run

```sh
frog run main.flet --release --pgo-generate sample.profraw
frog build main.flet --pgo-use sample.profraw -o build/answer
```

Use representative input. Clang instruments the first build and collects execution counts. The second build uses those counts. A speedup is workload-dependent. Use the same compiler, source revision and entry function for both steps. If an export selects `showAnswer`, train with `frog build main.flet --entry showAnswer --pgo-generate app.profraw -o build/training`, run `./build/training --check` and set `"pgoUse": "app.profraw"` in that export profile. Clang may discard counters for changed control flow. Set `LLVM_PROFDATA` to the path of a matching `llvm-profdata` when necessary. On macOS the default is `xcrun llvm-profdata`. Both commands accept raw and merged profiles for `--pgo-use`. A generation output must end with `.profraw`.

## Build a Python wheel

```sh
frog build ../math/math.flet --python --python-package demo_math --wheel-version 1.2.3 -o build/python-demo
python3 -m pip wheel --no-build-isolation --no-deps --no-index build/python-demo/python -w build/wheels
```

The generated package wraps a native shared library. Choose a Python identifier for the module and a numeric release version. A wheel targets the current platform. Use `--for python` to package a command-line application.

See also [optional packages](optional-packages.md).
