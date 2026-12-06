# std.env

`std.env` reads the process's environment variables, but only the ones the project grants. Every call is checked
at run time against the application's `capability env` line: a name it does not grant is refused whether or not the
variable is set.

## Use it

```flet
include std.env as env;
```

## Example

With `capability env HOME` in the application's `project.pad`:

```flet
include std.env as env;

print(env.get("HOME") ?? "no home");
```

## Functions

| Function | Answers |
|---|---|
| `get(name: String): String?` | the variable's value, or null when it is not set |

Failures, at run time:

- FLET3006: the name is not among those the project grants. The message names the line to add to the manifest.
- FLET3002: the name is empty, or holds `=` or a NUL character.

## Capabilities

The module stands for the `env` capability, at two levels.

**What the application grants.** The application's `project.pad` names the variables its code may read:

```text
project app {
    capability env HOME, "FROG_*"
}
```

- A name is matched exactly, case included; a trailing `*` makes it a prefix (`FROG_*`). In the project block a
  pattern with `*` is written in double quotes; a plain name may stay bare.
- `capability env` with no words grants every variable.
- With no `capability env` line, `frog run` and `frog test` grant no variable: every `get` fails with FLET3006.
- `forbid env` refuses the capability to the whole project; with a `capability env` line as well, the manifest
  contradicts itself (FLET1526).

**What a library package declares.** A package whose code includes `std.env` declares it:

```text
project acme.config {
    capabilities env
}
```

Without that line the package does not compile (FLET1736). `frog add` grants it in the project's `frog.lock` and
says so; a later version that starts asking for `env` must be approved again.

A command-line tool's `sandbox { env = [...] }` block can narrow the variables further for that tool; it never
widens them.

## Where it runs

Platforms: windows, macos, linux, android, ios.

Docs/PACKAGES.md, "What a running program may reach", and FROGLET_SPEC.md §15.4.8 describe the run-time grants that
`std.env`, `std.fs` and `http` share.
