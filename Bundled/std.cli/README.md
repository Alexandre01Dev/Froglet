# std.cli

`std.cli` gives a command-line program what it needs of its terminal: the words it was started with, the standard
error, and the standard input. It reaches nothing the user did not hand the program (the arguments they typed, the
input they piped), so it asks for no capability.

## Use it

```flet
include std.cli as cli;
```

## Example

```flet
include std.cli as cli;

fun main(args: List<String>): Int {
    if (args.length == 0) {
        cli.eprint("usage: greet <name>");
        return 64;
    }
    print("Hello, " + args[0]);
    return 0;
}
```

`frog tool` and `frog x` give a command's arguments both to its entry function (`args: List<String>`, as above) and
to `cli.args()`, so a function deeper in the program can read them without having them passed down.

## Functions

Arguments and environment of the terminal:

| Function | Answers |
|---|---|
| `args(): List<String>` | the words the program was started with, without the program's own name |
| `isTerminal(): Bool` | whether a person is at a terminal: neither the input nor the output is redirected |
| `frogPath(): String?` | the frog executable to start for a frog command of the program's own (a native tool's library calling frog), or null when frog has none to name |

Standard error:

| Function | Does |
|---|---|
| `eprint(text: Any)` | writes a line to the standard error; a value that is not a String is shown as `print` shows it |

Standard output, for a program that frames its own messages (a language server's `Content-Length`), native programs
only:

| Function | Does |
|---|---|
| `writeText(text: String)` | writes the text as it is and flushes: no line end after it, no cut past 16 KiB as `print` has, and no `\n` written as `\r\n` on Windows |

Standard input:

| Function | Answers |
|---|---|
| `readLine(): String?` | the next line of the standard input without its line end (`\n`, or `\r\n`), or null at the end of the input |
| `readAll(): String` | the rest of the standard input |
| `readText(byteCount: Int): String?` | the next `byteCount` bytes of the standard input as UTF-8 text (fewer at its end), or null at the end of the input; native programs only. On Windows the input is read as bytes from the first call on, so read a message's header lines with `readText` too |

A line longer than 16 MiB, input longer than 16 MiB for `readAll`, a `byteCount` outside 0 to 16 MiB, input that
cannot be read or output that cannot be written fails with the run-time error FLET3007.

## Capabilities

None. A package that includes `std.cli` declares nothing in its `capabilities` line, and an application adds no
`capability` line for it.

## Where it runs

Platforms: windows, macos, linux.

The `frog` command-line tool registers the module for the programs it runs (`frog run`, `frog tool`, `frog x`).
Docs/PACKAGES.md, "Command-line tools", describes how a package declares commands whose entry functions use it.
