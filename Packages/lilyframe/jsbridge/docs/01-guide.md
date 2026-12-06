# Guide

`lilyframe.jsbridge` runs JavaScript from a Froglet program, in worlds that LilyFrame's JS bridge makes: each a QuickJS
runtime and context of its own (quickjs-ng 0.18.0), optionally with LilyFrame's emulated DOM. It is the bridge
LilyFrame's own hosts run pages' scripts in, with the same limits.

## A world

`open(memoryLimit, stackSize, dom)` makes one. The limits are in bytes, 0 for QuickJS's defaults; `dom` adds window,
document, timers and events, the DOM LilyFrame's hosts give pages. No page is loaded into it: `document.body` is null,
and elements are made with `document.createElement` and read on their own. A world owns its runtime until
`dispose()`, which `using var world = … { }` calls at the end of the block.

A world can do nothing outside itself unless granted: no file, no network, no process. `grant(capabilities)` says what
it may reach, as JSON (`{"net": {"allow": ["https://example.com"]}}`) or a manifest's `capability` lines, and only
before anything ran in it; afterwards grants never change. Even granted, a world made from Froglet has no host to
carry its requests out (next section), so today a grant only decides what would be refused.

## Running code

| | |
|---|---|
| `eval(code)` | a script; its completion value as JavaScript's `String()` writes it, `""` for `undefined` |
| `evalModule(code, filename)` | a module (`export` allowed); its imports are refused: no host loads them |
| `call(name, argument)` | a global function with one string argument; `Err("no such function")` when there is none |
| `runJobs()` | the promise jobs that are due; how many ran |

Each gives `Err` with the exception's message (`TypeError: …`) when the script threw, and `Err("the time budget ran
out")` when it ran past `setBudget(ms)`; the world stays usable after both.

Promise callbacks do not run by themselves: a program that uses promises calls `runJobs()` after its calls, as a
host's event loop would.

## What a world made here does not have

Froglet cannot hand C a function yet, so the world has no host callback:

- what its scripts ask of a host (console output, fetch, `script.load`, focus) is refused as a denied request is;
  `console.log` writes nothing;
- a worker's news is not signalled: `pending()` says whether there is some, and `runJobs()` or a call serves it;
- `lfjs_set_wake` and the host table stay unbound until callbacks cross.

Not wrapped either: compiling to bytecode and the code cache (`lfjs_compile_to_bytecode`, `lfjs_cache_script`, in
[the C API](03-c-api.md)), whose results are binary texts `frog bind` reads only up to their first NUL; and
`lfjs_source_hash`, a 64-bit hash that does not cross past Int64's range.

## Threads and memory

A world is used from the thread that made it, one call at a time. Making one needs about 1 MiB of stack left on the
thread. `memoryUsed()` is what the engine holds; past `memoryLimit` an allocation fails inside the script, and the
call returns `Err`.

## Platforms

The library is built for linux-x64 and win-x64 (`native/<platform>/`). No macOS build exists yet. A V8 build of the
same bridge (WebAssembly, module workers) is planned as a package of its own, `lilyframe.jsbridge_v8`, with this API.
