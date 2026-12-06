# std.process

`std.process` runs a program of the system the application runs on (`uname`, `cmd`, `sw_vers`) and reads what it
printed, within bounds of time and size. It is the native-command half of calling each system natively; the other
half is `extern` with `@platform`.

## Use it

```flet
include std.process as process;
```

## Example

One command per system, chosen with `when platform`:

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

The `ios` arm calls no program: iOS, like the web, starts no other program.

## Functions

| Function | Does |
|---|---|
| `run(program: String, arguments: List<String> = []): Int` | runs the program and waits for it; returns its exit code (0 when it succeeded) |
| `output(program: String, arguments: List<String> = []): String` | runs it and returns what it printed on its standard output; an exit code other than 0 fails, with the start of its standard error in the message |

- `program` is a name the system finds on its PATH, or a path.
- No shell is involved: the program is started directly, and each argument reaches it as one argument, so text from
  the program's data cannot become another command.
- The program's standard input is closed at once.

Bounds: a program runs at most 30 seconds and prints at most 1 MiB on its standard output (and, apart, on its
standard error); a host may choose other bounds. Past either, it is stopped together with its children.

Failures, at run time:

- FLET3005: the program cannot start, runs too long, prints too much, or (for `output`) exits with a code other
  than 0.
- FLET3002: the program is empty or holds a NUL character, or an argument is not a String.

## Capabilities

The module stands for the `process` capability.

- **An application** requests it in its `project.pad` with `capability process` (no reason is needed: no system asks
  the user). Including `std.process` without that line is the compile error FLET4202.
- **A library package** whose code includes it declares `capabilities process` in its own `project.pad` (FLET1736
  otherwise), and the project grants it in `frog.lock` (`frog add` does, and says so).
- `forbid process` refuses it to the whole project. No run-time grant narrows it: a program it starts reaches
  whatever the user can.
- Command-line tools (`frog tool`, `frog x`) are refused `process`, whichever package of their graph holds it.

## Where it runs

Platforms: windows, macos, linux, android.

Tiers: vm (the bytecode virtual machine) and il (typed IL).

FROGLET_SPEC.md §15.4.8 is the contract; Docs/froglet/platforms.md shows it beside `extern` and `@platform`, and
Examples/FrogletPlatforms in the Froglet repository is a complete project that uses it.
