# Debugging a program: `frog debug`

`frog debug` is a debugger for editors. It speaks the Debug Adapter Protocol over its standard input and output, so any
editor that knows the protocol can stop a Froglet program on a line, walk through it and look at its variables. You do
not type it in a terminal: the editor starts it.

- **VS Code**: press F5 in a `.flet` file (`Editors/VSCode/README.md`, "Debug a Froglet file or project").
- **Neovim**: the `froglet` adapter with nvim-dap (`Editors/Neovim/README.md`).
- **Another editor**: the adapter's command is `frog debug`, without arguments.

Try it on [`Examples/Froglet/debugging/orders.flet`](../../Examples/Froglet/debugging/orders.flet): the lines worth a
breakpoint are marked `here`.

## What it does

| You want to | How |
|---|---|
| Stop on a line | A breakpoint. On an empty line, a comment or a function's header, it moves to the next statement |
| Stop only in one case | A condition (`order.count > 5`), or a hit count (`3`, `>= 3`, `% 10`) |
| Print without stopping | A log message: `total is {result}` |
| Go on by one step | Over a call, into it, out of the current function |
| See the values | The variables of each call on the stack, the module's variables, and what is inside lists, maps, objects, records and enum values |
| Ask for a value | An expression in a watch, a hover or the console: names, members, indexes, arithmetic, comparisons, `&& \|\| ??`, strings with `${…}` |
| Stop on an error | Uncaught errors (on by default), or every error |
| Stop now | Pause. A program that sleeps stops when it wakes up |

An expression never changes the program: calls, assignments, functions and new lists are refused. That is also why an
object shows its fields, not its `toString`, and why two objects are equal in an expression only when they are the same
one, even when their class has `equals`.

A condition that cannot be evaluated does not stop the program: the breakpoint is shown as not verified, and the console
says why.

## The launch configuration

| Name | Meaning |
|---|---|
| `program` | A `.flet` file, a `project.pad`, or a project's folder. A project's `startup` function or event runs after the file |
| `cwd` | Where the relative paths of `program`, and of the program itself, start |
| `args` | The program's arguments (`std.cli.args()`) |
| `stopOnEntry` | Stop before the first statement |
| `noDebug` | Run without stopping |
| `entry` | The function to run after the top level, as `frog run --entry` |
| `maxInstructions` | Stop the program with an error after this many instructions |

## Limits

- The program runs on Froglet's bytecode machine, not as native code: it is much slower than with `frog run`, and what
  only shows in a native program (a data race, a C library, the memory of the process) does not show here.
- The machine has `std`, `std.math`, `std.fs`, `std.env`, `std.cli` and `std.process`. A program that needs another
  native module (`std.http`, a page's `std.dom`, an `extern`) is refused when it is launched, with the reason.
- The standard input and output belong to the editor: what the program prints goes to its console, and its input is empty
  (`readLine()` gives null). A program it starts with `std.process` has an empty input too, and what it prints goes to
  the error output. On Windows, a debugged program cannot start another one.
- `"backend": "il"`, `"native"` and `"web"` were run by the C# frog's adapter, without the debugger. This one refuses
  them: use `frog run` or `frog build --target web`.

## How it is made

The machine (`Tools/FletVm`) asks a hook before each instruction (`FletDebugHook`), and only then: without a debugger it
takes its usual fast paths. `Tools/FletVm/Debugging/Debugger.flet` answers, from the table of lines and variables that
every compiled file carries (`Bytecode/DebugTable.flet`). `Tools/FrogCliSelfHost/src/Cli/DebugSession.flet` turns its
stops into the protocol's messages; a worker reads the editor's messages while the program runs.
`Tools/FrogCliSelfHost/tests/Debug.sh` checks it all by talking to `frog debug` as an editor does.
