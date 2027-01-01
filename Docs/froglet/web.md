# Froglet in the browser: `frog build --target web`

`frog build --target web` turns a site whose page logic is Froglet into plain HTML, CSS and JavaScript that any
browser runs, with no plug-in and no WebAssembly. The `logic.flet` that LilyFrame runs natively (`frog build --lib`,
[c-abi.md](c-abi.md); LilyFrame's `docs/froglet-page-logic.md`) builds unchanged: the same exports, the same effect
text, checked by the same rules. One source tree builds for every target, and the program asks which one it runs on
only where it must (see "One code base, several targets" below).

This page is the contract. The implementation is in `Froglet.Js/Web/`:
- `FletWebCompiler.cs`: a module's bytecode to an ES module, through the typed lowering the C backend uses;
- `JsFunctionEmitter.cs`: one function's bytecode to structured JavaScript;
- `froglet-lib.js`: the module runtime, linked chunk by chunk;
- `froglet-page.js`: the page runtime;
- `FletWebSite.cs`: the site build.

The command is `Tools/FrogCli/Cli.BuildWeb.cs`. The language-level rules (std.platform, per-target files, Int) are
in FROGLET_SPEC.md §15.3.

## Quick start

```bash
frog build --target web site/            # a site: written to site-web/ (or -o <folder>)
frog build --target web scoring.flet     # one module: build/web/scoring.js, its export funs its exports
```

The site's page names its logic as LilyFrame reads it:

```html
<button id="increment" data-on-click="increment">Add one</button>
<script type="application/froglet" src="logic.flet"></script>
```

The build writes the page with that tag replaced:

```html
<link rel="modulepreload" href="logic.js"><script type="module" src="froglet-page.js" data-froglet="logic.js"></script>
```

It also writes `logic.js` beside the page and one `froglet-page.js` at the site's root. Every other file is copied
as it is, except `.flet` sources and `.lily/` (native builds). The output folder may not be inside the site. A page
names at most one Froglet script (`FLETJS011`).

For the LilyFrame counter (`examples/FrogletPageLogic/site`), the CLI prints:

```text
Built the site for the web
  logic.js  2.9 KiB (1.2 KiB gzipped)
  froglet-page.js  5 KiB (2.6 KiB gzipped)
  3 files written to ...
  page runtime parts: send, timer
```

## The contract

The logic exports the functions the native host calls, with the same signatures:

| Export | Called |
| --- | --- |
| `start(): String` | once, when the page has loaded its logic |
| `handle(kind: String, action: String, id: String): String` | for an event: its type, the handler attribute's value, the element's id or `""` |
| `timer(id: Int): String` | when a timer the logic set is due |
| `message(channel: String, payload: String): String` | when the page's channel delivers a message |

Each call returns its **effects**: one per line, fields separated by tabs, with `\\`, `\t` and `\n` escaped in a
field. These are exactly the lines LilyFrame's `froglet.rs` reads:

| Effect | Fields | What it does |
| --- | --- | --- |
| `text` | id, text | the element's text (`textContent`) |
| `attr` | id, name, value | an attribute set |
| `rmattr` | id, name | an attribute removed |
| `log` | text | a console line |
| `timer` | id, ms, `0` or `1` | calls `timer(id)` after ms, and again every ms when `1`; the same id replaces it |
| `cancel` | id | the timer stopped |
| `send` | channel, payload | a message to the host, through the page's channel |

`froglet-page.js` checks a batch as the native host checks it. If one effect breaks a rule, the whole batch is
refused, nothing is applied, and the console says why (`froglet: the logic's effects were refused, none applied:
...`):
- at most 1 MiB of effects, 10,000 effects, and 1,024 live timers (counted over the batch: a `timer` adds its id, a
  `cancel` removes it);
- the exact field count; known escapes only; Int fields read as Rust reads an `i64` (a leading `+` is allowed);
- a timer's delay clamped to 0 .. 2,147,483,647 ms; a repeating timer runs at least every 4 ms;
- attribute names match `[A-Za-z][-\w:.]{0,255}`, never `on*` (in any case) and never `srcdoc`;
- in a URL attribute, no `javascript:`, no `vbscript:`, and no `data:` other than raster images (`data:image/...`
  but not `data:image/svg...`). The URL attributes are `href`, `src`, `action`, `formaction`, `data`, `poster`,
  `background`, `cite`, `codebase`, `longdesc`, `lowsrc`, `dynsrc`, `ping`, `manifest`, `icon`, `archive`,
  `classid`, `profile` and `usemap`, matched on the name after its last `:`. The scheme is read as the URL parser
  reads it: leading control characters and spaces dropped, tabs and line breaks removed, the first 64 characters,
  ASCII lower case.

An effect on an id that is not in the page is a console warning, and that effect is skipped, as natively. If the
logic throws, the error goes to the console (`froglet: FLET2003: ...`) and the page goes on.

LilyFrame's `native/lilyframe-host/tests/froglet_web.rs` holds the two runtimes to this:
- the native library and the web build of the counter return the same effects for the same 16 calls;
- `froglet-page.js` and `froglet.rs`'s `parse_effects` take and refuse the same 50,000 seeded batches, and take the
  same number of effects from each.

### Events

The element nearest the event's target with `data-on-<type>` receives the event. The search starts at the target
itself and goes at most 4,096 steps up. The logic's `handle(type, value, id)` is called with that attribute's value
and that element's id.

A **click** is a press and a release of button 0, sent to the nearest element holding both, as LilyFrame's host
makes it. A press on one button released on another is no click on either; it is a click on their common
ancestor. A click with no pointer behind it is one too: Enter or Space on a button, or assistive technologies
(`click` with `detail` 0). Other types (`keydown`, `input`, `pointermove` ...) are listened for when a page names
them, at load or later through an `attr` effect that sets a `data-on-*` attribute.

### Channels: where `send` goes and where `message` comes from

The script's `data-channel` attribute names the channel (it is kept by the rewrite, as `data-origin` is):

| `data-channel` | `send(channel, payload)` | `message(channel, payload)` |
| --- | --- | --- |
| `console` (default) | `froglet: message <channel> <payload>` on the console | — |
| `none` | dropped | — |
| `post` | `postMessage({froglet: "send", channel, payload}, origin)` to the parent frame or the opener | a `message` event from `data-origin` (the page's origin by default) carrying `{froglet: "message", channel, payload}` |
| `frame:<id>` | `postMessage({froglet: "message", channel, payload}, origin)` to the window of the page's `<iframe id="<id>">` (nothing when there is none) | a `message` event from that iframe's window and from `data-origin` (the page's origin by default) carrying `{froglet: "send", channel, payload}`: what the iframe's page sends by `post` |
| `fetch:<url>` | `POST <url>` with `{"channel", "payload"}` as JSON | the response: one `{"channel", "payload"}` or an array of `[channel, payload]` |
| `ws:<url>`, `wss:<url>` | a WebSocket frame `{"channel", "payload"}` (queued until the socket opens) | each frame, read as for `fetch` |

**Routes: one channel elsewhere.** `data-route-<channel>="<transport>"` sends that channel's messages through
another transport, any of the table's; the other channels keep `data-channel`'s. An embedded page can then talk to
the window that frames it on one channel and to its server on another:

```html
<script type="application/froglet" src="app.fletx" data-channel="fetch:api/message"
        data-route-pond="post" data-origin="vscode-webview://…"></script>
```

- The channel's name is matched in lower case (HTML lowers attribute names): `send("Pond", …)` takes
  `data-route-pond`. A channel's name in a route is letters, digits, `-`, `_` and `.`; the rewrite drops any other
  `data-route-` attribute.
- Each transport is made once, however many channels name it (one `message` listener for `post`, one socket for a
  `ws:` address), and what any of them receives goes to the logic's `message`.
- `froglet.channel`, when a page script sets it, still takes every channel.

**A token from the address.** A local server that hands its page a secret puts it in the address's fragment, which no
request, log or `Referer` carries: `http://127.0.0.1:52811/embed#token=3q2-7w…`. `data-fetch-token="<header>"` on the
script has every `fetch:` transport (data-channel's and the routes') send that `token` parameter of the fragment in
the header it names (`data-fetch-token="X-Pond-Token"` for `pond view`). The token is read once, when the transport is
made, and sent only:
- when the header's name is a name (a letter, then letters, digits and `-`, 64 at most): anything else is ignored;
- when the fetch address is on the page's own origin: a `fetch:` to another site never gets it;
- when the fragment has a `token`: without one no header is added.

FrogLight's native host does the same for a page built with `frog build --lib`, the token coming from the environment
(LilyFrame's `docs/froglet-page-logic.md`).

A page script can replace the channel: `froglet.channel = (channel, payload) => ...`. It can also call the logic:
`froglet.message(channel, payload)`.

### Hooks

`froglet-page.js` puts `globalThis.froglet` on the page:
- `froglet.effects[name] = {n, check(fields), apply(fields)}` registers an effect of the page's own before the logic
  starts. `n` is its field count, the name included. `check` throws a message to refuse the batch, and `apply`
  runs in order with the others. An unregistered name is refused, so the page fails closed. The registry has no
  prototype, so `constructor`, `__proto__` or `toString` names no effect.
- `froglet.channel` replaces the channel; `froglet.message(channel, payload)` calls the logic's `message`.
- `froglet.parse(text)` checks a batch as the runtime does. It returns the effects or throws the refusal, for hosts
  and tests.

The **structure effects** (`html`, `insert`, `remove`, `move`: LilyFrame's branch `lily/scalpel-v2`) are not in this
runtime yet. They will be effects like the others, with their bounds. Until then a page that needs them can
register them through `froglet.effects`, at its own risk.

## One code base, several targets

One source tree builds for every target. This is a requirement, not a convenience: the web build takes the same
`logic.flet`, and a program never forks into one copy per platform. What differs is asked for, or replaced, where
it differs and nowhere else.

**Asking.** `std.platform` is offered by every host that offers `std`:

```flet
include std.platform as platform;

export fun start(): String {
    if (platform.isWeb()) { log("in a browser, " + platform.form()); }
    return drain();
}
```

| Function | Native build | Web build |
| --- | --- | --- |
| `target()` | `"native"` | `"web"` |
| `isNative()`, `isWeb()` | `true`, `false` | `false`, `true` |
| `name()`: what the root's `data-platform` says | a library attached to a page (`frog build --lib`): what the page's root says, which LilyFrame's host sets from the device (`"android"` on a phone); otherwise the operating system the code was built for: `"windows"`, `"macos"`, `"linux"`, `"android"`, `"ios"` | `"web"` |
| `form()`: what the root's `data-form-factor` says | a library attached to a page: what its root says (`"mobile"`, `"tablet"` on a phone or a tablet); otherwise `"desktop"` | read when the program starts: `"mobile"` when the pointer is coarse and cannot hover (`(hover: none) and (pointer: coarse)`), `"tablet"` when it is and the screen's shorter side is at least 600 CSS pixels, else `"desktop"` |
| `isMobile()`, `isTablet()`, `isDesktop()` | from `form()` | from `form()` |

`target()` is a constant of the build, so a backend can fold the branch away. Natively, `name()` is the system the
build is for, which today is the machine that builds it (native builds are for their own machine).

The tablet test reads the screen, not the viewport. On a phone, a page without a viewport meta is laid out 980 px
wide, which a width media query would take for a tablet.

**Replacing.** A module may have a per-target file beside it: `keys.web.flet` or `keys.native.flet` next to
`keys.flet`. For that target, it replaces the whole module, so it declares everything the module exports there.
This applies to modules found by name (`include keys as keys;`, `import keys.shortcut;`) and to the entry file
(`frog build --target web logic.flet` reads `logic.web.flet` when it exists; `frog build --lib` reads
`logic.native.flet`). An include by explicit path is not redirected. Put only what differs in the per-target file:
a shortcut's text, a gesture's name, a layout constant.

**The page side.** The root element carries two attributes (LILYFRAME_MOBILE_PLAN.md §9), with the values of
`name()` and `form()`:

| | In a browser (`froglet-page.js`) | In LilyFrame's host (`froglet.rs`) |
| --- | --- | --- |
| `data-platform` | `web` | the device the host was told (`lilyframe_compiler::device`): the operating system, `android` or `ios` on a phone |
| `data-form-factor` | `mobile`, `tablet` or `desktop`, as `form()` reads it | the device's: `desktop`, or `mobile` / `tablet` on a phone or a tablet |

Natively, `std.platform` reads the same two attributes when its library is attached to a page (`nativeplatform.name`
and `nativeplatform.form`, FletCDom.cs's `froglet_platform_text`), so the logic and the page's CSS never disagree;
LilyFrame's `tests/froglet_dom.rs` checks it with the device set to windows/desktop, android/mobile and ios/tablet.

The CSS can then follow the platform without a script, alongside its media queries:

```css
[data-form-factor=mobile] button, [data-form-factor=tablet] button { min-height: 44px; }   /* touch targets */
:root:not([data-platform=web]) .install-banner { display: none; }                          /* natively */
[data-platform=macos] .shortcut::after { content: " (Cmd)"; }
@media (max-width: 600px) { main { padding: 12px; } }
```

Tests:
- `WebBuildTests.StdPlatform_AnswersWebInAWebBuildAndNativeOnTheVirtualMachine`;
- `StdPlatform_FormInABrowser_FollowsThePointerAndTheScreen` (phone, tablet, mouse);
- `PerTargetFiles_ReplaceTheirModuleForTheirTargetOnly` (`keys.web.flet` replaces `keys.flet` on the web only);
- `page-shim-test.mjs` checks both attributes: a phone upright and sideways, a tablet, a small tablet, a mouse with
  a big or a small screen;
- LilyFrame's `froglet_web.rs` checks the host's two attributes.

## Two builds of a page

This page describes the C# frog's web build, which turns each function into JavaScript. The frog written in Froglet does so
too, by another way that takes more ([a page without its machine](#a-page-without-its-machine)); where it does not know a
part of a program, the page keeps the bytecode and runs it (`Tools/FrogCliSelfHost/web/froglet-vm.js`). Both forms take the
same programs:

| | C# frog | Frog written in Froglet |
| --- | --- | --- |
| `async`, `await`, `sleep`, Futures | refused (FLETJS002) | run; a failure nobody awaits is FLET2032 |
| `Set`, `Deque`, `PriorityQueue`, `SlotMap`, sorted and persistent collections | refused (FLETJS002) | run; a `PersistentMap` is read in the virtual machine's order |
| `try` and `catch`, structs, `equals`, `hashCode`, `toString` | refused (FLETJS002) | run, as on the virtual machine |
| `Int8` to `UInt64`, `Float32` | refused (FLETJS003) | run, each kept in its range (FLET2005) |
| a Float, a record, an enum value or a struct as a Map's key | stops when it runs (FLETJS005) | keys by their value |
| workers, files, processes, `std.http`, `extern` | refused | a warning when it is built, FLET3301 if the page gets there; `extern` is refused |

A page's calls, and the values within values that `==` compares, go some thousands deep, where a native program has the
room for more: past that the program stops with FLET2027.

What follows, but for the refusals of the first table, holds for both.

## What the web build takes

The web build compiles the bytecode the VM runs: the compiler checks and lowers the source as for every other
backend. The typed lowering the C backend uses gives each value its type, and each function becomes structured
JavaScript (blocks, loops, `if`/`else`; no interpreter loop, no `switch` on a program counter).

**In:**
- `Int`, `Float`, `String`, `Bool` and `null` (Float: see below);
- `List` and `Map` (insertion order), records and enums, with typed and gradual (`Any`) values and the run-time
  checks of typed parameters and returns (`FLET2005`, `FLET2006`);
- top-level functions (exported or not, calling each other in any order), globals and the module's top-level code;
- functions as values: lambdas and closures, which capture their variables by reference as on the VM (a captured
  variable is a cell the closure and its maker share), called with the VM's checks (`FLET2028`, `FLET2029`);
- `if`, `while`, `for` over ranges, lists and maps, `break` and `continue`; string concatenation;
- the standard natives `print`, `str`, `len`, `typeOf`, `Int`, `Float`, `min`, `max`, `clamp`, `panic`, `assert` and
  `range`;
- `throw` of an `Error` (`Error("CODE", "message")`), `panic` and `assert`, uncaught: the run stops with that
  error, as the VM's does, and a page logs it (`froglet: CODE: message`);
- `std.json`, `json.decode<T>` and `json.encode<T>` included ([json.md](json.md));
- the members:
  - of String: `length`, `isEmpty`, `contains`, `startsWith`, `endsWith`, `indexOf`, `substring`, `replace`,
    `trim`, `toUpper`, `toLower`;
  - of Float and Int: `toFixed(digits)`;
  - of List: `length`, `last`, `add`, `removeAt`, `contains`, `indexOf`, `clear`, `pop`;
  - of Map: `length`, `containsKey`, `get`, `set`, `remove`, `clear`;
- `std.platform`;
- classes: fields and their literal or empty defaults, constructors, `this.x = …`, inheritance, overriding (a method
  overridden below the receiver's static type is dispatched through the instance's class, the others are called
  directly), interfaces, `is`, and identity equality; an instance is a `$O`, its class's definition and its fields
  (`Froglet.Js/Web/froglet-lib.js`);
- list slices, `l[a:b:step]`, their bounds normalized as the virtual machine normalizes them;
- `std.math` (FROGLET_SPEC.md §13.8): the browser's `Math`, but for `round` (half away from zero, as on every backend)
  and `pow` (C's: `pow(1.0, NaN)` and `pow(-1.0, Infinity)` are 1.0).
- `std.webgl` and `std.webgl.names`: the browser's WebGL2 ([below](#webgl2-stdwebgl)).

The run-time errors are the VM's, with their codes:
- overflow `FLET2003`;
- division by zero `FLET2002`;
- a collection changed while it is iterated `FLET2504`;
- a typed parameter or return given another type `FLET2005`, `FLET2006`.

**Refused, with a diagnostic at the source line** (nothing is emitted half-way):

| Code | What |
| --- | --- |
| `FLETJS001` | a native function with no JavaScript implementation (a host's own modules) |
| `FLETJS002` | `try`/`catch` (an uncaught `throw` is in), structs, a class's `equals`/`hashCode`/`toString` hooks and a field whose default is a `Set` or another collection, `async`, `Set` and the other collections (use List and Map), `extern` |
| `FLETJS003` | the sized numbers (`Int32`, `Float32`, `UInt8`…): only `Int` and `Float` numbers are in the web build |
| `FLETJS006` | a run-time check of a type the web build does not represent |
| `FLETJS007` | a member not listed above, or a member of a value whose type is unknown when compiled (give it a type) |
| `FLETJS008` | an export a page cannot call: generic, async, overloaded, or taking a `ref` parameter |
| `FLETJS009`, `FLETJS010` | control flow or types the emitter could not rebuild (a compiler bug: please report it) |
| `FLETJS011` | a site error: a Froglet script that names no `.flet` beside the page, a missing file, two scripts in a page |
| `FLETJS020`, `FLETJS021` | an `@compute` function outside the compute subset, or an `@compute` misplaced ([compute.md](compute.md)) |
| `FLETJS022` (warning), `FLETJS023` | no clang for wasm32: the `@compute` functions stay JavaScript; clang failed on their C |

`frog build --lib` and `--target web` cannot be combined.

### WebGL2: `std.webgl`

The whole WebGL2 API, under its own names and typed. `std.webgl.names` holds its 559 constants.

```froglet
include std.dom;
include std.webgl;
include std.webgl.names as GL;

export fun start() {
    const screen = document.getElementById("screen");
    if (screen == null) { return; }             // no such element in the page
    const gl = webgl2(screen);
    if (gl == null) { return; }                 // no WebGL2 here
    gl.clearColor(0.1, 0.2, 0.3, 1.0);
    gl.clear(GL.COLOR_BUFFER_BIT);
}
```

- `webgl2(canvas, options)` gives the context, or null. Its objects are the browser's own.
- `Float32Array`, `Int32Array`, `Uint32Array`, `Uint16Array` and `Uint8Array` are made from a length, a list or another
  array. `get` and `set` check the index (FLET2501). `part(from, to)` is a view of the same numbers, from one index up to
  another that is left out; `asInts` is a view too.
- `matrixProduct`, `matrixInverse` and `matrixPlace` compute 4 by 4 matrices in place, in a `Float32Array` of 16.
  `matrixReach` says how far a ball is from the eye, squared, once a matrix has moved it, or -1 when it is out of sight.
- `requestAnimationFrame`, `onScreen` (is the element seen?), `onPixels` (its size in pixels of the screen),
  `lessMotion` and `copyPicture` (from one canvas to another).
- `onContent(element, changed)` calls `changed` when elements came into it or left it, at any depth.
- `loadBytes(address, most, done)` gives `done` the bytes as a `Uint8Array`. It gives null when there are none, when
  the site refuses this page, or when there are more than `most`. `imageOf(bytes, type, done)` gives an image that
  `texImage2D` takes, or null.

A page that uses none of it does not carry it. A native program has no `std.webgl`; a page built as a native library has it ([c-abi.md](c-abi.md#pages-abi-2)). Shaders are written in
[DEW](shader.md) or in GLSL.

### Int: Number where it can, BigInt where it must

Froglet's `Int` is a 64-bit signed integer, and in the web build every `Int` operation stays exact:
- An `Int` is a JavaScript **Number** while it is a safe integer (|n| ≤ 2^53 − 1), which covers every counter, index
  and id a page uses.
- Beyond that it becomes a **BigInt**, up to the 64-bit range.
- A result outside the 64-bit range fails with `FLET2003`, where the VM and the native build fail.

So arithmetic gives the same values on every target. The fast path is one `typeof` test and one range test per
operation; the BigInt path is taken only beyond 2^53.

### Float: a number where the type is known, a box where it is not

An `Int` and a `Float` are both JavaScript numbers, yet Froglet keeps them apart: `2` is an Int and `2.0` a Float,
`typeOf` and `str` tell them apart, and `7 / 2` is 3 while `7.0 / 2` is 3.5. So the web build gives a Float two forms:
- where the typed lowering proves a value a Float (a `Float` local or parameter, the result of Float arithmetic, a
  typed function's Float return), it is a plain JavaScript **number**, and arithmetic on it is plain `+ - * / %`;
- where the type is only known at run time (an element of a List, a record field, a Map value, an `Any`, a captured
  variable's cell, a native's argument), it is a **box** `$F` holding the number, so that it never passes for an Int.

The emitter boxes and unboxes at the boundaries, and the runtime helpers (equality, `$S`, `$X`, `typeOf`) know the
box. An exported function's Float parameters take a page's numbers.

What a Float does is the VM's (`FletVirtualMachine`, `FletStandardFunctions`):
- Int and Float mixed: the Int is read as a double (`1 + 0.5` is 1.5);
- `/` and `%` by zero (or -0) fail with `FLET2002`, as for Ints, rather than giving an infinity;
- `==` compares numbers as doubles (`2 == 2.0`), NaN equals NaN (.NET's `double.Equals`);
- a Float is false when it is 0 or -0 (NaN is true);
- `Int(x)` truncates; NaN, the infinities and values outside the Int range fail with `FLET2009`;
- `min`, `max` and `clamp` follow `Math.Min` and `Math.Max` (NaN wins, -0 is below 0); `clamp` with a NaN or
  reversed bound fails with `FLET3002`;
- `str` and `print` write a Float as .NET's `"G"` does: the shortest digits that read back as the same double,
  `1E+17` from 18 integer digits up and `1E-05` below 0.0001, `-0`, `NaN`, `Infinity` (`$fs` in froglet-lib.js);
- `x.toFixed(digits)` (0 to 20 digits, else `FLET3002`) writes as JavaScript's `toFixed` below 1e21: the decimal
  closest to the exact double, the larger on a tie (`(1.005).toFixed(2)` is `1.00`, `(2.345).toFixed(2)` is
  `2.35`), `-0.00` for a small negative, `0.00` for -0. From 1e21 up it writes the integer's exact digits, where
  JavaScript would switch to an exponent. The VM (`FormatFixed`, exact with BigInteger) and the C runtime
  (`froglet_text_to_fixed`, 128-bit and decimal arithmetic) write the same.

A Float as a Map key is refused at run time (`FLETJS005`), as records and collections are. Tests:
`Floats_ComputeAndPrintAsTheVirtualMachine`, `FloatFormatting_MatchesTheVirtualMachineOnRandomDoubles` (1500
doubles of every magnitude, printed and passed to `toFixed`), `FloatDivisionByZero_FailsAsTheVirtualMachine`.

The differences from the VM are listed exactly. Each has a test in `WebBuildTests`:

| Where | VM (`frog run`) | Web build (and the native C build) |
| --- | --- | --- |
| `<`, `<=`, `>`, `>=`, `==` between Ints beyond 2^53 | compares them as doubles: 2^53 and 2^53 + 1 compare equal | compares them exactly |
| run-time error messages | the VM's text | the same code, wording that may differ |
| execution budget | the VM's instruction budget (`FletExecutionOptions.InstructionBudget`, 1,000,000 by default) stops a runaway call | no budget: a runaway loop holds the page, as JavaScript's would; deep recursion ends in the browser's stack overflow |
| printing a value (`print`, `str`) | at most 16,384 characters, 4,096 elements and 256 levels, cycles shown as `<cycle>` | no limit, a cycle is not detected |

At the boundary, an `Int` an export returns is a Number or a BigInt as above, and an `Int` argument may be either.
The page runtime parses Int fields of effects (timer ids, delays) into a Number when safe, and into a BigInt
otherwise.

## Size: what a page pays for

### Inspect a build

```sh
frog build --target web notes -o out --report weight.txt --budget "1 MB"
```

Open the report and look at the heaviest page first. A failed budget names the page.
The estimate counts files before transport compression. A sheet may name fonts that
the browser never requests. Scripts may load more files later. Measure the first
screen with a cold cache, scroll, and check the network again. Inspect process and
graphics memory separately.

The default build lets identical files share an address, joins sheets when it can
preserve their order and relative URLs, and adds preload hints. A copy at the old
address can still be needed by a script. Keep the entire output directory.
Use a separate output directory with `--no-optimize` for comparison. That switch
also skips the weight report and budget check.

### A page that displays its own sources

The compiler leaves source files out of the web directory. A tutorial may read
one back as text after the first screen appears. In a separate build, list the
public examples explicitly, one relative path per line. Use the same names that
the page requests. The lab accepts .flet, .fletx and .moss files in existing
output directories and refuses to replace other content.

```sh
node Examples/Froglet/web_weight/lab/public.mjs notes out public-examples.txt
```

Open this build over HTTP and exercise every example. For a page taken from a
larger site, keep the same neighbouring folders for shared styles, scripts and
fonts. A successful weight check cannot detect a missing file fetched at runtime.

### A page without its machine

The frog written in Froglet writes a page's module as JavaScript alone. The other form, bytecode with the machine that runs
it (`froglet-vm.js`), is a choice:

```sh
frog build --target web app.fletx -o out                   # app.js, and nothing beside it to run it
frog build --target web app.fletx -o out --no-direct-js    # app.js as bytecode, and froglet-vm.js
```

A project says the same for all its builds, in the `project` block of `project.pad`; `--direct-js` wins over it:

```
direct-js = "off"
```

The compiler follows the values through the whole program. It leaves out the checks that cannot fail, puts short functions
where they are called, and takes of the runtime what something names. The results, the texts and codes of the errors, the
order of the events and what a page refuses (elements, addresses, attributes) stay the same. `call(name, ...)` still answers
for every named function of the program that the module holds. Small pages gain the most: the machine was most of their
weight. In a large one most of what is left is the application itself.

The machine stays in these builds:

| Build | Why |
| --- | --- |
| a module that holds something a step does not know | the build says which file and why: `app.fletx keeps froglet-vm.js: ...`. It is no error |
| `--no-direct-js`, `direct-js = "off"` | asked for |
| `--dev` | to look into a page: functions keep their names, the bytecode is there to read, and the build is quicker. `--dev --direct-js` writes the small form |
| `--keep-all`, `--no-optimize`, `optimize = "off"` | nothing is made lighter |
| a program compiled in the page itself, with no server | it runs on the machine, which stops a program that never ends and gives an error its line |

A script that reads or changes `froglet-vm.js`, or the `run({...})` of a module, asks for `--no-direct-js`. In JavaScript
alone, names are one or two letters long and change from one build to the next: call the module's functions by their names
(`call`, or the exports of a program). A build into a folder that already holds a `froglet-vm.js` leaves it there, for the
pages built earlier; build into a new folder to be rid of it.

`frog check --watch`, `frog test` and `frog debug` build no page: this changes nothing for them.

`Tools/FrogCliSelfHost/src/Cli/Direct/` holds the steps; `DirectPage.flet` says their order. To check them:

```sh
node Examples/Froglet/web_weight/check/check.mjs <frog> <work folder>     # 73 programs, ten seconds
node Examples/Froglet/web_weight/check/forms.mjs <frog> <work folder>     # every example of the documentation, in both forms
node Examples/Froglet/web_weight/check/compiler.mjs <frog> <work folder>  # the largest page, which compiles those examples
node Tools/FrogCliSelfHost/tests/DirectWeb.mjs /path/to/frog
bash Tools/FrogCliSelfHost/tests/DirectRefusals.sh
```

`Examples/Froglet/web_weight/lab/apply.mjs` is the prototype of the same steps: it writes the same form from a build made with
`--no-direct-js`, and `check/proofs.mjs` breaks each of its proofs in turn to see that a program notices.

### Lossless image trials

The following tools work on a copy. Both require a fresh destination outside the
input directory. Run them from the repository root.

```sh
node Examples/Froglet/web_weight/lab/png.mjs out out-png
node Examples/Froglet/web_weight/lab/webp.mjs out webp-trial
```

The PNG trial keeps addresses and ancillary chunks. It tests new row filters on
non-interlaced, eight-bit RGB and RGBA files and compares the decoded rows before
keeping a smaller result. Animated PNGs pass through unchanged.

The WebP trial needs cwebp and dwebp. It converts each distinct eligible PNG once
and compares all four channels, including colour under transparent pixels. Its
manifest lists the original addresses and the smaller candidates. The tool leaves
the pages untouched. Check colour profiles and every consumer of the address
before changing formats. Neither trial runs as part of a normal build.

Keep the first view readable before loading an animation. Pause work out of view
and on hidden tabs. Test returning to the same position. When trying smaller
fonts, keep a fallback for user input and test accents and punctuation. Check
both languages and interactive states before removing a style that went unused
in a single trace.

### Runtime size

The two runtimes are linked by use:
- **The module runtime** (`froglet-lib.js`) is cut into chunks, each naming the chunks it needs. The compiler keeps
  only the chunks the module's code names. The counter's `logic.js` carries 656 bytes gzipped of runtime; a module
  that uses no List, Map or BigInt arithmetic carries none of their code.
- **The page runtime** (`froglet-page.js`) has optional parts between `//#if <part>` and `//#end`:
  - `timer` and `send` are kept when the logic's string constants name the effect;
  - `post` (with `frame`), `fetch` and `ws` are kept when the page's `data-channel`, or one of its `data-route-` attributes, names
    that channel;
  - `route` (inside `send`) is kept when the page has a `data-route-` attribute.

  An effect the build dropped is then refused as unknown, so the page fails closed. Comment lines and indentation are
  dropped from the built file.

**Budget: the page runtime stays under 3,200 B gzipped with every part in.** `WebBuildTests.PageRuntime_StaysUnderItsGzippedBudget`
holds it there. The budget was 3 KiB (3,072 B) until the `route` part (89 B gzipped) took the runtime to 3,117 B; a
page that names no route does not carry it. Today:

| | Raw | Gzipped |
| --- | --- | --- |
| `froglet-page.js`, every part | 6,360 B | 3,117 B |
| `froglet-page.js`, the counter's parts (effects, timer, send) | 5,267 B | 2,663 B |
| `froglet-page.js`, the effects alone (text, attributes, logs) | 4,171 B | 2,192 B |
| the counter's `logic.js` (its code and 656 B gzipped of runtime) | 3,002 B | 1,243 B |

Gzipped as the CLI prints it (.NET, smallest size); the bench below uses Node's gzip at level 9, a few bytes apart.

## Against Vue, Preact and Svelte

The bench compares the same counter in four implementations:
- the count, "Add one", "Reset" disabled at 0, a status line;
- a clock ticking every second;
- a console line every fifth count.

Froglet is the LilyFrame example as `frog build --target web` writes it. Vue 3.5.46 uses `h()` render functions
and the runtime-only build. Preact is 10.29.8 with hooks. Svelte 5.59.2 uses runes, compiled by `svelte/compiler`.
All three are bundled by esbuild 0.25.12 with `--minify` in production mode. The 1,000-row list was not run: it needs
structure effects, which this runtime does not have yet.

Setup:
- Windows 11, headless Chromium 149 started with `--enable-precise-memory-info --js-flags=--expose-gc`;
- a local server with no caching and cross-origin isolation, 2026-12-01;
- each page in a fresh iframe, 40 rounds interleaved.

The byte figures are for the runtime as committed. The times and memory were measured just before the root's two
platform attributes and the prototype-free registry were added, with a runtime 67 B smaller gzipped.

The figures are medians. Two runs are shown where they differ.

| | Froglet | Preact | Vue | Svelte |
| --- | --- | --- | --- | --- |
| JavaScript, raw | **8,166 B** | 13,567 B | 56,408 B | 58,183 B |
| JavaScript, gzipped (each file alone, summed) | **3,893 B** | 5,689 B | 22,581 B | 21,685 B |
| page and JavaScript, gzipped | **4,792 B** | 6,353 B | 23,244 B | 22,350 B |
| time to "Count: 0" (from navigation start; two runs) | 12.7 / 16.1 ms | 12.3 / 14.5 ms | 14.9 / 18.4 ms | 15.0 / 17.8 ms |
| a click, to the DOM updated (500 clicks × 5; two runs) | 0.069 / 0.058 ms | 0.071 / 0.063 ms | 0.073 / 0.054 ms | 0.082 / 0.071 ms |
| of which synchronous in the event handlers | 0.051 ms | 0.031 ms | 0.029 ms | 0.042 ms |
| JS heap the page adds, after a full GC | **30.5 KB** | 34.1 KB | 88.4 KB | 69.2 KB |
| memory the browser attributes to the frame, above a blank page (one sample) | **77–99 KB** | 165–194 KB | 404–437 KB | 278–364 KB |

Froglet minified again by esbuild is 3,656 B gzipped. The `frog build` output is already compact, and the bench
ships it as written.

What the figures say:
- **Bytes.** Froglet ships about two thirds of Preact's JavaScript and a sixth of Vue's or Svelte's.
- **Start.** All four are within the noise of each other: the page's own bytes dominate at this size. Froglet loads
  two modules, and the `modulepreload` the build writes fetches them at once rather than one after the other.
- **A click** costs the same in all four, about 0.06 to 0.08 ms. Froglet's part is synchronous: event, logic, checked
  effects, DOM, all in the handler. The frameworks schedule their render after the handler.
- **Memory.** Froglet and Preact are close on the JS heap; Vue and Svelte hold two to three times more. In what the
  browser attributes to the frame, Froglet is the smallest.

To run it: copy `Tests/Froglet.Js.Tests/Web/bench/` outside the repository, then run `npm install` and
`node build.mjs <the site-web folder of the counter>`. Then run `node serve.mjs site 8766`, open
`http://localhost:8766/harness.html` in a Chromium started with the flags above, and run `node summary.mjs`.

## Dev eval: the evaluation console

The Studio's Run console evaluates a Froglet expression in a running web app, as `frog debug` evaluates one in a
paused program, with one shape for both.

- **Request** (host to app): `{id, expr, scope?}`. `scope` is `"global"` (the entry module, by default) or the name of
  a screen or a store: the file name of one of the app's modules (`counter` for `counter.fletx`), whose private
  variables and store fields are then in scope (`count()`).
- **Answer**: `{id, ok: true, value, type, ms}`, or `{id, ok: false, error: {message, line, column}}` with the position
  inside the expression (1, 1 for a failure at run time). `value` is written by `FletValuePreview` (Froglet/Debugging):
  at most 4 KB, 20 elements or fields of a collection or record then `… (+N)`, 4 levels deep. `type` is the static
  type, or the runtime one when the static type is `Any`. `ms` is the evaluation's time.
- **Dev build only.** `frog build --target web --dev` (`FletWebCompiler.CompileFile(path, host, dev: true)`) keeps every
  function, record and enum and the whole runtime, and appends `froglet-dev.js`: `$ev` (a direct `eval` inside the
  module, so it sees the module's variables) and the agent listening on the channel `froglet.eval`. A build without
  `--dev` contains none of it (no `eval`, no agent, no compiler: the expression is compiled by the host).
- **The host's part**: `FletWebEvalSession.Open(entry)` once per running dev build. `Prepare(request)` compiles the
  expression with the real compiler, as a function appended to the scope's module, then renames the compiled
  JavaScript's functions, globals and definitions to the page's (by name and declaring file). It answers at once
  (a compile error) or gives the payload `{id, js}` to post to the page on `froglet.eval`. The page answers on the
  same channel with the value bounded as a tree; `Complete(payload)` formats it into the answer.
- **`frog debug`**: DAP's `evaluate` while paused keeps `result`, `type`, `variablesReference`, and adds `id` (the
  argument `id`, else the request's `seq`), `ok`, `value` and `ms` to its body. A failure keeps DAP's error response
  (`success: false`, `body.error.format`) and adds `id` and `ok: false` to the body and `message`, `line`, `column` to
  `body.error`. `expr` is accepted for `expression`; `scope` is the stopped frame. The debugger still refuses calls and
  assignments; the web console runs them.

### Hot reload

A dev build of a std.dom app takes a new version of itself without losing its stores' state.

- **The host's part**: `FletWebEvalSession.PrepareReload(entry)` builds the edited app for dev and gives the
  payload `{type: "reload", js, templates}` (`js` the new module, `templates` its markup templates by id), to post to
  the page on `froglet.eval`, the console's channel. When the source does not build, there is no payload (`IsSuccess`
  false) and `Diagnostics` says why. The page's notice comes back on the same channel; `Complete(payload)` returns it
  unchanged (a message with a `type` is a reload notice, not an answer). From a `reloaded` notice on, `Prepare`
  compiles against the new program.
- **The page's part** (froglet-dev.js): the running module reads every store field, adds the templates the page
  lacks, and imports the new module (a `data:` URL). It then stops: its timers are cleared, its listeners removed, and
  the body is put back as it was before `start`. The new module takes the values back by field name and its `start`
  runs. From then on the old module hands the page's messages to the new one.
  - A field that still exists with the same type keeps its value. Records, enums and classes in it are rebuilt with
    the new module's definitions.
  - An added field takes its default value.
  - A removed field is ignored.
  - A field whose type changed restarts from its default, with a warning on the console. So does a field holding
    something that cannot be carried over: a record, enum or class whose fields or variants changed (names or
    types), a function, an element.
- **The notice**: `{type: "reloaded", statePreserved: true}` when every field of the new version that existed before
  kept its value. An added or a removed field alone is an ordinary edit: nothing the new version reads was lost.
  Otherwise it is `{type: "reloaded", statePreserved: false, reason}`, with one reason per field reset, joined with
  "; ": `field count: type changed`, `field spot: the record Point changed`. A field is named `store.field` (the
  store's file name) when the app has more than one store. When the new module does not load (it throws at its top
  level), the page sends `{type: "reloadFailed", reason}` and the old module keeps running.
- **Dev build only**: the store table (`$dst`: each field's name, type, getter and setter), the definitions' shapes
  (`$ddef`) and the module's `__froglet_dev` export exist only with `--dev`. The production build contains none of it.
- **Limits**: only stores carry over. A screen's private variables and `state` restart, and `start` runs again. Changes
  the old module made outside the body (the head, the title) stay.

## Tests

- `Tests/Froglet.Js.Tests/WebBuildTests.cs`:
  - the counter on the VM and in JavaScript gives the same effects for the same event script;
  - the language features print the same as on the VM;
  - Int exactness and `FLET2003`; the comparisons beyond 2^53;
  - `FLET2002` and `FLET2504`; the export argument checks;
  - the refusals; std.platform; per-target files;
  - the site rewrite (and a page in a sub-folder); the page runtime's parts and budget;
  - it runs `page-shim-test.mjs`.
- `Tests/Froglet.Js.Tests/WebHotReloadTests.cs`: a dev app's store set from the console, then reloaded with the same
  source, a field added, a field removed, a field's type changed, a record's shape changed; the production build has
  no reload code.
- `Tests/Froglet.Js.Tests/Web/page-shim-test.mjs` runs the page runtime in Node with a DOM shim and a fake clock:
  - the counter; the security checks one by one; timers (floor, replace, cancel, the bound);
  - handlers and clicks; channels; hooks;
  - effects named after Object's members (`constructor`, `__proto__`) refused;
  - `data-platform` and `data-form-factor`.
- LilyFrame `native/lilyframe-host/tests/froglet_web.rs`:
  - the native and web builds of the counter return the same effects;
  - `froglet.rs` and `froglet-page.js` take and refuse the same 50,000 batches;
  - the root carries the host's `data-platform` (its system) and `data-form-factor` (`desktop`).
- In a browser, the exported counter was clicked six times. It shows "Count: 6", Reset is enabled, and the console
  says `froglet: message milestone 5`. Its capture was compared with FrogLight's native one through `overlay.mjs`.
  The card, the text and the button states are the same. They differ in the text's antialiasing, the clock (1 s
  against 8 s, the time each run took), and FrogLight's selection highlight on "Reset" after the repeated clicks.
