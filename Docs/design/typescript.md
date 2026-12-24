# TypeScript, compiled by Froglet

Design note, 23 December 2026. No code of it is on the main branch yet: `claude/typescript` holds the first slice, `claude/typescript-types` and
`claude/typescript-meaning` the repairs of its review, still to be joined, and `claude/typescript-trial` the programs of the trial. The note rests on a trial of 22 and 23 December: a prototype of the front end and
of its hook in frog, JavaScript's library written in Froglet, nine modules and about twenty small programs translated by hand to find the rules,
and measures. The author's request is settled: Froglet's own compiler turns well-typed TypeScript into machine code, with no engine inside,
everything lives in one library, `interop.typescript`, and the speed is compared with Node and with Bun. Section 8 lists what is still to decide.

Unless said otherwise, a figure is processor time (user and system) on one Apple M2 that other work kept busy, with Node 22.24.0 and Bun 1.5.0.

## 1. What a developer writes and sees

```typescript
// cart.ts
export interface Line { name: string; price: number; quantity: number; gift?: boolean }

/** What a cart costs; a gift costs nothing. */
export function total(lines: Line[]): number {
  return lines.filter((line) => !line.gift).reduce((sum, line) => sum + line.price * line.quantity, 0);
}
```

```froglet
using interop.typescript;

import cart.{total, Line}

print(total([Line("tea", 4.5, 2), Line("cup", 7.25, 1)]));   // 16.25
```

Nothing is installed or generated, and there is no `node_modules`. The language is announced as every other one is: at the top of the file, in
`project.pad`, or on the import line. Without it, `FLET1399` gives the line, and `frog check` and `frog fix` write it. `frog run app.ts` runs a
TypeScript program by itself, and a `.ts` file can import a `.flet` file by its path. A default export is imported as `default`.

An error is shown in the `.ts` file, never in the Froglet that frog wrote:

```text
error FLET1362: This may be undefined: test it first, or write ?.price.
  --> cart.ts:4:10
  |
4 |   return lines[0].next.price;
  |          ^^^^^^^^^^^^^
```

The prototype runs the program above and gives this error today; only the `using` line is not known to it. Its codes, free on this branch and on the one of foreign files:
`FLET1360` syntax, `FLET1361` a module or a name not found, `FLET1362` a type or a form that is not compiled, `FLET1369` a mistake of frog itself, which asks to be reported.

## 2. Approaches compared

| | A. An engine (QuickJS, Bun, V8) | B. Translation to JavaScript | C. A front end that writes Froglet text | D. A front end that builds the compiler's tree |
|---|---|---|---|---|
| Machine code by Froglet's compiler | no | no | yes | yes |
| Needed beside the program | the engine | an engine to run the result | nothing | nothing |
| Calls between the two languages | converted at a border | converted at a border | ordinary calls | ordinary calls |
| Any JavaScript of npm | yes | yes | no | no |
| Froglet's targets (native, JVM, web) | native only | web only | all, as far as each goes | all, as far as each goes |
| Cost when compiling | none | small | the text is read again: 49 ms for 4,114 lines | none |
| When the front end is wrong | not our code | not our code | the compiler checks the text and refuses it | a wrong tree can go through |

**C is chosen.** A and B do not give what is asked. C and D give the same program; C keeps the compiler unaware of TypeScript, its output can be
read, and `.dew` files and C, Rust, Python, Java and C# files already work this way, with a map of places for errors and the editor. The 49 ms (the
least of five runs of 20 readings) are Froglet's lexer and parser on the written text; the prototype reads 5,144 lines of TypeScript in 37 ms.
If that second reading weighs one day, D can replace C behind the same hook.

## 3. The hook and the library

**The hook.** One new file, `Hosting/SourceLanguage.flet` (59 lines), says what a language of modules is to the compiler: its `extensions()`; `load(path, text, isEntry)`, which
gives the Froglet of a file, the names it offers and those it leaves out, with the reason; `problems()`, each at its place; `placeOf` and `placed`, from the written Froglet back
to the `.ts` file; `begin()` and `another()`, which forget what was read or give the editor a fresh copy.

The rest is about 180 lines in ten files: `Compilation/SourceModuleGraph.flet` (97 lines: find the file, load it, bind its names), `CompileDriver.flet` (a `.ts`
entry, errors put back in place), `Hosting/FletHost.flet`, and in `Tools/FrogCliSelfHost/src/Cli/` `AnalysisSession.flet` (gives the host the language), `LspModules.flet`,
`LspNavigation.flet`, `LspNames.flet`, `Watch.flet`, `Commands.flet`, `ProjectManifest.flet`. No word of TypeScript is in the compiler. To add for the announcement: the
language's name, so that `checkAnnounced` and `InteropLines.flet` treat it as the others. frog with this hook was built and ran the programs of the trial.

**The library**, `Tools/FletSelfHost/Bundled/interop.typescript/`:

- `front/`: lexer, parser, module finder, checker, writer. The prototype has about 6,400 lines. Its parser reads 1,053 of the 1,054 JavaScript files of npm (the last
  one has an escape that modules forbid) and writes 1,050 of them back to what Bun's parser sees as the same program; the other three differ by licence comments.
- `runtime/`: JavaScript's semantics in Froglet, 9,189 lines in the trial: numbers as text, UTF-16 strings, regular expressions, `Date` with time zones, `Map` and `Set`, V8's
  sort, JSON, `console.log` as Node prints it, promises and timers, `BigInt`, typed arrays, `Intl` for `en-US`, `process`.
- `tests/`: each case is a `main.ts` with the output Node gave, kept beside it. Neither Node nor Bun is needed to run them.

## 4. From TypeScript and JavaScript to Froglet

The front end reads the whole program: every rule that says "flows" follows each value through assignments, arguments, returns and fields.

| TypeScript | Froglet |
|---|---|
| `number` | `Float`. An `Int` inside a function, or a field nobody sees, when frog proves that the value is whole, stays under 2^53 and is never `-0` (indexes, counters, enums); a Froglet caller always sees `Float` |
| `string` | `String`, whose indexes are UTF-16 units in both languages |
| `T \| undefined`, `T \| null`, `x?: T` | `T?`; the static type says which of the two is printed. `Any?` with a value for `undefined` where one type has both and the program tells them apart |
| `any`, `unknown`, a type parameter, a union of primitives | `Any?`. Generics are written once (a `max` took 271 ms, 147 ms when typed); an exported one gets a typed front for Froglet callers |
| object type, interface, literal | a class with these fields. Two types with the same fields, one flowing into the other, are one class |
| several classes seen through one interface | a common base class when each can have one; otherwise an interface, and fields are read after a test of the class |
| union told apart by a literal (`kind: "a"`) | an abstract class, and one class for each member |
| `Record<string, T>`; tuple | a dictionary that keeps JavaScript's order of keys; a class, or a list when it is spread, walked or counted |
| class, accessor, `#x`, static | a class, `get_x` and `set_x` methods, a private name, a static. A class used as a value is an object that knows its name, its test and its constructor |
| closure, arrow function in a field | a closure; a method when nothing assigns the field again. Each turn of `for (let i ...)` has its own `i` |
| `x === y`, `if (x)` | by the static type: `NaN` differs from itself, `0`, `""` and `NaN` are false |
| `xs[i]` out of range, `xs[xs.length] = v` | `undefined`, `NaN` in arithmetic; the list grows by one |
| `throw` of any value, `catch`, `finally` | an `Error`, or an error that carries the value |
| generator; `async`, `await`, `Promise`, timers | a class that keeps its locals and its state; `async fun`, and a queue that runs in Node's order |
| changing an array or a `Map` while walking it | defined in JavaScript, `FLET2504` in Froglet: a loop by index, or the library's own map |
| modules | a file is a module whose top-level code is one function, run once in JavaScript's order. Files that import each other are one module. An exported variable is read live. `tsconfig.json` paths, JSON, folders and `.js` standing for `.ts` are found as TypeScript finds them |
| names | a Froglet keyword gets a `_`; a class name used in two files gets its file's name (`FLET1310` otherwise) |

How far this holds. By these rules, applied by hand, nine modules (from an LRU cache to a small language) and twelve small programs print what Node prints. JavaScript's library: 25 of 26
cases are byte for byte Node's output, among them six thousand random regular expressions; the last one differs on purpose, by the last digit of `Math.sin` and its like, which ECMAScript leaves
to each engine (Bun differs from Node there too). Four more cases came at the end, and the whole set was not run again. An uncaught error gives the same standard output and exit code 1; the trace
is ours. The prototype itself compiles a smaller language: functions, classes, optional values, arrays, modules.

### What is refused

The first four messages are in the prototype; the others are proposed.

| Form | Message |
|---|---|
| what may be `undefined` is used | This may be undefined: test it first, or write `?.price`. |
| a type that depends on itself with nothing written | What `fib` gives depends on itself: write its type after its parameters. |
| an empty array or object with no type | Nothing says what this array holds: write its type, `const names: string[] = []`. |
| `import "node:fs"` | `node:fs` is a module of Node, and no Node is in the program: what frog has of it is in Froglet's own library. |
| holes: `xs[9] = 1` far past the end, `[1, , 3]`, `delete xs[1]`, `new Array(3)` | This leaves empty places: use `push`, or `Array.from({ length: 5 }, () => 0)`. `delete`: `xs.splice(1, 1)` takes the element away. (While running, when the index is only known then.) |
| `const f = timer.tick` when `tick` uses `this` | `tick` loses its `this` here: write `() => timer.tick()`. |
| `arguments`, `this` in a plain function | Write the parameters: `(...values: number[])`. |
| `eval`, `new Function`, `Proxy`, experimental decorators, `Object.defineProperty`, `Object.setPrototypeOf`, `X.prototype.y =` | frog compiles this program before it runs: an object cannot change its kind while running. |
| `extends Array`, `extends Promise`, a mixin given a class worked out while running | Only a class known when compiling can be extended here: keep the array in a field. |
| `(p as any).tag = "late"` on a class | `P` has no `tag`: declare it, `tag?: string`. |
| a cast or a guard that lies | for the author to decide, section 8 |

## 5. Speed

Eleven programs, translated by hand by the rules above, outputs compared with Node's. One run each on 23 December (`nbody` and `matrix`: the better of two), milliseconds of processor. "Int" uses `Int`
wherever a person can prove it; "Float" keeps every number a `Float`. Repairs were tried the night before, with an older frog: read that column by itself.

| Program | Node | Bun | Int | Float | Repairs tried (Node and Bun that night) |
|---|---|---|---|---|---|
| nbody: objects, floats | 4422 (1) | 659 | 615 | 805 | |
| matrix: arrays of rows, closures | 894 | 661 | 747 (2) | 4649 | 2686, 899 with the closures' types, 720 with cheaper bounds (1128, 861) |
| sieve: large arrays | 1027 | 711 | 1221 | 2112 | 1376, 892, 805 (1197, 838) |
| fannkuch: small arrays, indexes | 516 | 318 | 359 | 2401 | Float: 2500, 916 with the conversion in place |
| trees: many small objects | 499 | 333 | **3629** | 3507 | 4121, 1019, 889, 697 (625, 384) |
| words: `Map`, `split`, sort | 700 | 500 | 506 | 593 | 611, 398, 322 (827, 569) |
| text: a page built by pieces | 2963 | 2424 | 1080 | 3718 | 1344, 868, 721 (3520, 2954) |
| sort: a million objects, a comparator | 3913 | 2398 | **6581** | 7049 | 6589, 3266 (4762, 2417) |
| expr: lexer, tree, evaluation | 936 | 614 | **1788** | 1926 | 2064, 1676, 1450, 1090, 942 (986, 700) |
| pipeline: `map`, `filter`, `reduce` | 2735 | 741 | 250 | 896 | |
| events: queue of closures | 1203 | 664 | **1897** | 2869 | 2139, 1579, 1174, 1019 (1353, 659) |

(1) V8 gives up its fast code because the Sun starts with whole numbers; with other numbers Node takes 705 to 749 ms. (2) The closures' types were already written by hand in this form.

Without repairs, Froglet beats Node on six programs of eleven. With them, only `trees` stays behind Node (697 against 625), and five stay behind Bun:
`fannkuch`, `trees`, `sort`, `expr`, `events`. The gain of `sort` comes from R3 and from V8's own sort written in Froglet. Memory is lower than Node's except for `sieve` and `events`: 1.2 MB against 37 for `nbody`, 126 against 589 for `pipeline`.

Real modules, repeated 20 or 30 times (Froglet, Node, Bun): store 126, 443, 141; graph 277, 651, 300; entities 969, 1499, 848; parser 497, 575, 156; LRU cache
**1871**, 858, 914. These programs weigh 720 to 807 KB and take 3 to 8 MB; Node takes 81 to 92.

The library is the weakest point. Froglet against Node: a bit-shifting random generator 321 to 5; `JSON.parse` of 400 KB 16 to 2; a tokenizer by regular expression 57 to 5; sorting
200,000 numbers with a comparator 265 to 28 (37 with Froglet's own sort); a queue by `shift` 799 to 326, and 2 for Bun; numbers as text 172 to 33.

### Repairs in Froglet's own compiler and runtime

None is about TypeScript: each makes Froglet programs faster or right too. `rt` is `Froglet/Native/froglet-rt.c` and its headers; `full-rt` is `Tools/FletLlvm/runtime/fletllvm-full-rt.c`.

| | Repair | Where | Seen |
|---|---|---|---|
| R1 | Know more classes that can never be on a cycle, so that the collector leaves them alone | `Tools/FletLlvm/Ir/Kinds.flet` (`leadsNowhere`), `cycleBit` in `FullEmitter.flet` | trees 4121 to 1019 |
| R2 | Give closures the kinds of their parameters and results, which are "any" today | `openFunction` in `Kinds.flet` | matrix 2686 to 899 |
| R3 | Let the checker know `charCodeAt` and `split` of a String, which the runtime has | `Cli/DefaultHostSurface.flet` | words 611 to 398, text 1344 to 868 |
| R4 | `List.resize` takes its room at once, where it adds one element after another today | `FLETLLVM_M_resize` in `full-rt` | sieve 1376 to 892, 846 MB to 91 |
| R5 | A `Float` used as an index: the conversion in place; `%` of whole floats by `Int` | `fletllvm_int_of_real` in `full-rt`, `fmod` in `rt` | fannkuch Float 2500 to 916, text Float 3718 to 1872 |
| R6 | No thread-local state in a program without workers | `FROGLET_RT_WORKERS` in `rt` and `full-rt` | trees 889 to 697, words 398 to 322 |
| R7 | Count references less: test the collector's colour in place at each release, move a new object into its field, read a field without counting | `froglet_cycle_candidate` in `rt`, `FullEmitter.flet` | events 1579 to 1174, trees 1019 to 889 |
| R8 | Closures of one function share one scope object | closures in `FullEmitter.flet` | events 2139 to 1579, with types written |
| R9 | Calls through an interface without a search by name | `fletllvm_call_method` in `full-rt`, `callMethod` in `FullEmitter.flet` | 309 by a base class, 690 by an interface |
| R10 | Fewer list version numbers and bounds failures in loops | `FullEmitter.flet` | matrix 720, sieve 805 |
| R11 | Bit operations on `Int`, which Froglet does not have | language and `FullEmitter.flet` | the generator above |
| R12 | Variables at the top of a file: slow, and never narrowed. The front end writes a function instead | `Kinds.flet`, `BytecodeCompiler.flet` | words 5296 to 611 |
| R13 | **Wrong answers**: `is Error` true for some ordinary objects in native programs; `x is alias.Interface`; `Int n = 3; Float a = n; print(a)` at the top of a file; the lost type of an imported class that may be null | `full-rt`, `FullEmitter.flet`, `BytecodeCompiler.flet` | small programs kept with the trial |
| R14 | `<` between two Strings (`FLET1224`); the worker check takes methods named `peek` or `find` for its own, by name alone | `BytecodeCompiler.flet`, `Cli/NativeToolchain.flet` | about 180 false errors when the front end joined frog |

## 6. npm

Counted in npm itself, 174 packages: 39 carry `.d.ts` files, none carries its `.ts` sources. An npm package is therefore JavaScript without types, and of its 1,054 files 30 % load modules of Node, 28 % use
`Object.defineProperty`, 26 % use `this` in a plain function, 12 % call `obj[name](...)`. Compiling that to the same answers, without an engine, is another project.

- **In**: the project's own `.ts` files, and packages that ship `.ts` sources, once `frog add npm` exists.
- **Read, not run**: `.d.ts`. The prototype's parser reads Deno's 23,337 lines of them and 438 of 439 symbols come back the same. They type what a program names; they hold no code.
- **Out**: `.js` packages, `.jsx` and `.tsx`, `node:` modules, native add-ons. The prototype says so: `'lodash' is a package: its code is JavaScript, which has no types to compile from.`

### A project that keeps its JavaScript

Asked by the author on 24 December 2026, for Unbound, which runs on LilyFrame applications written for Electron: a project mixes TypeScript, JavaScript and Froglet; its JavaScript stays in the engine
that the application has already (Node for the main process, V8 for the pages), and as much of its TypeScript as possible becomes machine code. No engine is added, so section 2 stands.

frog sorts the project's `.ts` files. What it compiles becomes one native package, by the way that `frog build --lib --for javascript` has today, and a module of the same name and the same exports
takes the file's place; all the rest is left as it is. Here a form that frog does not compile is no error: a report names each file, compiled or left, and the line that keeps it out.

A file is compiled when all of this holds:

1. frog compiles it, and every file that it imports: compiled code calls the engine only through a function it was given.
2. What crosses means the same on both sides. A plain object is copied when it crosses, so a file is left when it changes an object it was given, keeps one, or gives one that it goes on changing. An
   object of a class crosses as itself.
3. It is worth it. On an Apple M2 a call costs 0.1 microsecond, one with a short text 0.4, one with a list of 1,000 numbers 20 ([libraries.md](../froglet/libraries.md)): long work gains, a thousand small calls
   lose. The report gives the time of both, measured on the project's own run, and a file that loses is left. Section 5 says where V8 is still ahead.

**One piece aimed at, and written in Froglet.** Decided by the author the same day. `blur.native.flet` beside `blur.js` (or `blur.ts`) stands for it in the native version, and the web keeps the JavaScript. It is
the file per target that Froglet modules have (FROGLET_SPEC.md §15.3), with one difference: beside JavaScript it may export a part of the names only, and the others stay in the engine, so that one slow function is
replaced without the rest of its file. Nobody who imports `blur` changes a line. Where the types of the JavaScript are known, frog holds the two signatures to each other; `frog run --compare`, which runs two
engines for contracts today, would run both versions on the same values and show the first difference. A Froglet function that still needs the JavaScript is given it as a parameter, by rule 1.

**Froglet is offered, never required.** Decided by the author: an application runs with no Froglet written in it, and Froglet is the easy way to make it faster.

- The report puts first the files that take the most time and that frog does not compile: `blur.js: 40 % of the time, no types; write blur.native.flet`.
- One command writes that file with the right functions, their types as far as they are known, and bodies that say what is left to do. It writes over no file.
- What only Froglet has, its own screens, the graphics card, workers, is used from such a file, one at a time, next to the JavaScript that stays.

- **The sources are needed.** An application already published holds JavaScript, most often made small, and no types.
- **JavaScript alone** goes through the same front end, which lacks only its types. Those that comments (JSDoc) or a `.d.ts` beside the file give may do, checked when a value comes in: to be tried after this, on real files.
- **Tried on 24 December 2026**: a package of `frog build --lib --for javascript`, unchanged, in the main process of an application that `unbound-electron` opens (Node 22.24, a Mac with an M2): calls, errors, a function given,
  an `Async` form, the end of the program. A page asks the main process for it with `ipcRenderer.invoke`. No time was measured.
- **Not known yet**: whether a page can reach the native package without that detour, since it has no Node; what becomes of the state of a module that several workers load; `async` exports; a bundler that already joins the files.

## 7. Slices, in order

Each ends with its cases in `tests/`, a script `Tools/FrogCliSelfHost/tests/TypeScript.sh`, an example in `Examples/Interop/typescript/` and its lines in `Docs/froglet/`. From slice 3 on,
a generator also writes random well-typed programs, for which frog must print what Node prints.

1. **Functions beside a Froglet program.** The hook, the announcement, and what the prototype compiles: functions, `number`, `string`, `boolean`, arrays, interfaces, classes, optional values, several files, errors in
   place. Test: the prototype's programs, one refusal per message, a `.ts` changed two imports away. Done when section 1 works, by `frog run`, `check` and `build`.
2. **JavaScript's library.** The trial's library, tidied, with R11 and R13. Test: the Froglet side of its 30 cases, which needs no front end. Done when none differs from Node, `math-last-digit` apart.
3. **The types.** Unions, narrowing, literals as classes, dictionaries, tuples, inheritance, generics, computed types, destructuring, every statement, any value thrown. Test: the modules store, machine, format, validator and
   inject, and the small programs, compiled by frog and no longer by hand. Done when each prints Node's output.
4. **Beside JavaScript.** The sorting, the replaced modules and the report of section 6, for a program that Node runs; then the main process of an application on `unbound-electron`; then its pages. Test: a
   project of `.ts`, `.js` and `.flet` files gives the same output with and without frog, each rule that leaves a file has a program that would differ without it, and one real application runs. Done when
   the report's gain is measured, and no file that loses is compiled. Then the replaced piece, `name.native.flet`: one function of a `.js` file, the native version and the web one compared; a signature that
   does not fit is refused; the command that writes the first file, whose text compiles as it is.
5. **Order.** Generators, iterators, `async`, promises, timers, uncaught errors, import cycles, a constant read too early. Test: the modules lru, parser, entities and graph; the event-loop and promise cases.
6. **The editor.** Hover, completion, definition and rename through `.ts` files, `tsconfig.json`, `--watch`. Test: `Lsp.sh`.
7. **Speed.** R1 to R10 (each can start now, apart from this branch), then `Int` proved by the front end. Test: the eleven programs, outputs compared, instructions counted. Done when none is slower than Node.
8. **Everywhere.** Linux, Windows, jars, web pages. Test: slices 1 to 3, and 5, on each target.

## 8. For the author to decide

1. **Is `number` always a `Float` for a Froglet caller?** Recommended: yes. frog uses `Int` inside, where it proves it, and nobody sees it; a type that changes with the code would break callers.
2. **A cast or a guard that lies** (`JSON.parse(text) as User`, and the text holds something else). Node goes on with the wrong value; frog can stop with `FLET2012`. Recommended: stop.
   In the trial's program of lies, five lines differ from Node, all because of this.
3. **Does frog replace TypeScript's checker?** Recommended: no. frog finds the types it needs and refuses what it cannot work out; `tsc`, in the developer's editor, stays the judge of the rest.
4. **JavaScript packages of npm.** Recommended: refuse them with a clear message, as section 6 says, and look again after slice 7. The only other way is an engine, which the request excludes;
   a project that has one already keeps them in it (section 6).

## 9. What is not known yet

- **The front end has not compiled the modules or the speed programs.** They were translated by hand. The analysis that finds which values flow where, and which `number` is an `Int`, is unwritten.
  By hand again, `Int` found one function at a time gives `fannkuch` 703 ms, against 359 for the whole program.
- **Speed.** One full round on the newer frog, on a loaded machine; the repairs were tried program by program on an older frog, partly by editing the code it wrote. No program has all of them, and the `validator` and `machine` modules were not timed.
- **Random programs.** Three were generated (673 to 703 lines); none ran, because of `<` between two Strings.
- **Large projects.** The largest file compiled by the prototype is small, so compile time and the share of real code that is refused are unknown. The corpus had no TypeScript application.
- **The editor's part** of the hook compiles; no server ran with it. The second build of frog, on that day's sources, was not finished.
- **Other targets.** The JVM gave Node's output for the four modules tried. On the web, 8 programs of 18 do; the others need collections, futures and `Float` keys that the page's runtime lacks. Linux and Windows: not tried.
- **Small things.** A constant read before its value ends Node with 1 and the prototype's program with 2. `using interop.typescript` was decided after the trial and has run nowhere.
