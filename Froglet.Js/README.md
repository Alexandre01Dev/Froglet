# Froglet → JavaScript spike (not full A18)

> **The web build is separate from this spike.** `frog build --target web` (`Froglet.Js/Web/`) compiles typed
> modules and a site's page logic to ES modules and a page runtime. It is documented in
> [Docs/froglet/web.md](../Docs/froglet/web.md), with its targets, `std.platform`, sizes and benchmark. The rest of
> this page is about `FletJsCompiler`, the older single-buffer script spike.

This is an opt-in, experimental emitter for small **gradual, single-buffer scripts**. It is not a Froglet
backend for LilyFrame, a complete A18 implementation, a replacement for the VM, or a sandbox.

## API

Reference `Froglet.Js.csproj` and call `Froglet.Js.FletJsCompiler.Compile(string source)`. On success,
`result.JavaScript` is a complete, standalone ES module; save it as an `.mjs` file for Node. On any failure
it is `null`, and `result.Diagnostics` contains the rejection. There is deliberately no path, project,
host, or native-bindings parameter. The spike uses the same embedded syntax tree and compiler as the VM,
with the globally exposed standard library as its only host. It checks the source subset before linking,
then checks the compiler's call bindings and lowering before emitting JavaScript statements and expressions.
It does not run bytecode in JavaScript.

The module exports only synchronous `run(write)`, with fresh script state on each call and no initialization
at import time. Pass a synchronous function that accepts text, e.g. `run(chunk => process.stdout.write(chunk))`
in Node. No input, environment access, native bridge, or direct stdout access is exposed to Froglet.
Requires ES modules and BigInt support (a current Node.js suffices).

For this Froglet source:

```flet
var total = 2 + 3
if (total) { print("total", total); }
```

the module ends with (embedded helpers omitted):

```js
export function run(write) {
    const $rt = createRuntime(write);
    let $b0_total = null;
    $b0_total = $rt.binary("+", 2, 3);
    if ($rt.truthy($b0_total)) {
        $rt.print(["total", $b0_total]);
    }
}
```

## Supported source, exhaustively

- Bool (`true`, `false`), `null`, plain String literals with the compiler's escapes, and decimal **Int**
  literals in range. Strings must be well-formed UTF-16. The normal lexer supplies comments, separators,
  identifiers, and precedence. Parentheses can group expressions.
- Initialized `var` and `const` declarations **without type annotations**; scalar reads, simple `=` assignment
  to a mutable variable/parameter (also as an expression), expression statements and lexically scoped blocks.
- Unary `-` and `!`; `+ - * / %` for Ints and `+` for two Strings; `== !=` for all supported scalars;
  `< <= > >=` for Ints; short-circuit `&& ||` returning Bool. No JS coercion. Equality is exact for Ints,
  ordinal for Strings, and never compares different scalar kinds as equal.
- `if (condition) { … }` statements, optional `else if` chains and `else` blocks. Conditions and logical
  operators use Froglet truthiness: exactly `false`, `null`, `0` and `""` are falsey in this subset.
- Top-level `fun name(a, b) { … }` declarations with untyped, required, by-value parameters. Calls are
  positional, exact-arity, with a bare name bound by the compiler to a top-level user function or the
  standard `print` (variadic, including zero arguments). Functions can be forward-called, can read or write
  globals under normal VM rules, and can call each other without cycles. Evaluation is left to right, once
  per operand/argument. Explicit value returns, bare `return` and fall-through work as in the VM: the
  latter two produce `null`, but the inferred return contract can reject that value. In particular VM `Any`
  return contracts reject `null`; the emitter keeps this runtime check (`FLET2006`). Top-level storage
  starts as `null` before each declaration runs, as on the VM. `const` is enforced by Froglet validation.

Everything else is excluded, even if unreachable: all explicit types (including nullable/optional),
null coalescing/safe access, Float/units, collections/ranges, interpolation, compound assignment, unary `+`,
loops, if-expressions, members/indexing, classes/structs/interfaces, records/enums/match, Result,
ref values, exceptions/cleanup, events, async, nested/anonymous functions and function values (including
indirect calls), direct/mutual recursion, named/default arguments, module/include/import/export/use directives,
packages/extensions, strict mode and non-`print` natives (even `std.print` qualified access is excluded).
Malformed Froglet and invalid uses of supported forms still get ordinary compiler diagnostics.

## Numeric, printing and runtime limits

- `Int` uses JS `Number` in **[−9,007,199,254,740,991, +9,007,199,254,740,991]** (`±(2^53−1)`). Literals
  outside it are rejected with `FLETJS003` if they lex as Froglet Ints (otherwise the ordinary lexer error,
  e.g. `FLET1002`). Arithmetic uses exact BigInt intermediates inside the helper, checks every individual
  result, then narrows to Number. Results within the VM's signed-64-bit range but outside the spike range
  throw `FLETJS004`, even if later operations would return to range. True signed-64-bit overflow still throws
  `FLET2003`. Integer division truncates toward zero, remainder has the dividend's sign and zero never
  displays as negative zero. Zero divisors throw `FLET2002`; invalid dynamic operands throw `FLET2001`.
- `print` uses the scalar `FletValue.ToDisplayString` equivalents: lowercase `true`/`false`/`null`, unquoted
  String, invariant decimal Int. It passes one chunk per call to `write`, joining values with single ASCII
  spaces and appending **one LF**, including for an empty call. String contents are preserved, including
  existing CR/LF. It returns `null`. The VM compiler still decides what may be passed to the built-in
  (for example it rejects `print(null)` statically, but dynamic `null` values can be printed). This matches a
  VM `TextWriter` set to LF, not platform-dependent newlines or the granularity of individual writer calls.
- Rejections use `FLETJS001` for unsupported calls and `FLETJS002` for other unsupported forms/lowering.
  Runtime failures throw JavaScript `Error` with a `.code` and a prefixed message. Only the listed Froglet
  failures are modeled; no VM stack traces/source mapping, instruction budgets, resource-limit parity,
  or writer-exception wrapping. Output already written is not rolled back. Writer behavior is host-owned.

Names use collision-free generated bindings, and strings use JSON encoding; emitted source does not use
`eval` or `new Function`. These are code-generation precautions, not a security guarantee. Run only trusted
inputs in a trusted JS realm with an appropriate host writer and independent resource controls. Even without
loops or recursive function calls, nesting and an acyclic call graph can exhaust stack, time or memory.
Treat output as text, not markup.

## Tests and next steps

```sh
dotnet build Froglet.Js/Froglet.Js.csproj
dotnet test Tests/Froglet.Js.Tests/Froglet.Js.Tests.csproj -p:UseAppHost=false
dotnet test Tests/Froglet.Tests/Froglet.Tests.csproj -p:UseAppHost=false
```

The spike tests require `node` on PATH (missing Node fails the differential cases). They compare identical
source on the VM and Node, including four explicit A0 corpus scripts and their recorded stdout, and test
rejections, hygiene, and numeric/runtime behavior. The projects are opt-in and not added to the main solution;
the main test run does not take a new Node dependency.

Before product use, **A8** needs the language's async/Future and scheduler semantics, including error and
cleanup behavior; **A15** needs the actual strict edition and Bool/type rules, not a relaxed mapping of a
`strict;` header. **Full A18** needs a supported bound-AST backend, ES module linking, source maps v3,
explicit `IFletJsBindings`, the full supported value/control-flow semantics (including Float formatting,
units, Result, closures and exceptions), resource/security decisions, and differential coverage of the full
A0 corpus in gradual and strict modes with documented numeric divergences. This spike proves none of those.
