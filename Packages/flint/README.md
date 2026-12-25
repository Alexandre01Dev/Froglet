# Flint

Flint is an opt-in declarative validation addon, not an ownership or borrow checker.
Its rules are implemented once in the compiler and therefore also apply in the LSP and
before backend emission. A rule violation is a build error, not a suppressible analyzer warning.
Installing the package alone does **not** change the language.

## Enable it

For a local project, copy `froglet-package.json` from this directory into `flint/` beside
your `project.pad`, then add these entries to the project block:

```text
extensions = ["flint/froglet-package.json"]
features { flint.strict = [declarative] }
```

These are project manifest entries, not Froglet statements. No `use flint.strict;` or import
is needed. The profile applies to the project's entry and imported source modules, but
not to installed library packages or generated provider modules.

The same descriptor can be shipped inside a `.frogpkg`. After installing it, reference its
`froglet-package.json` using the project-relative path to its installed folder and authorize
the feature in the consuming project's manifest. There is no assembly loading or package
validator execution.

`flint.safe` enables `no-any`, `unused-imports` and `must-use-result`, without requiring
explicit types or changing the permitted declaration style. Profiles combine additively.

`flint.results` enables `must-use-result` alone. The native frog knows it without a descriptor, so it needs no
`extensions` line: `frog new` and `frog init` write `features { flint.results = [declarative] }` in the `project.pad` they
make. Delete the line to allow an ignored `Result`; add it to have the rule in a project that has none.

## Strict rules

| Rule | Requirement |
|---|---|
| `explicit-types` | Variable and parameter types, and function return types (including `Void`), must be written |
| `no-any` | No explicit `Any`, untyped `List`/`Map`, or expression whose compiler-inferred type contains `Any` |
| `explicit-mutability` | Mutable variables must use `var`; `const` and `readonly` remain available |
| `no-ref` | No reference declarations, parameters or expressions |
| `unused-imports` | Unused direct imports and individual grouped names are build errors |
| `must-use-result` | A `Result` cannot be thrown away: read it (`match`), propagate it (`?`), or ignore it on purpose with `var _ = save();` |
| `no-implicit-numeric-conversions` | Numeric assignments, arguments and returns require the same numeric type; write an explicit conversion such as `Float(value)` otherwise |
| `explicit-interop` | Each import of a file of another language names it on its own line: `import physics.{step} using interop.c;` (`FLINT1007`). Of the frog written in Froglet; not in `flint.strict`: `flint/interop.json` has it, as `flint.interop` |

The strict profile also forbids type-first variable declarations, null-skipping `for (... in collection?)`
and the `=>` lambda arrow alias (`fat-arrow-lambda`). Use `var name: Type`, a null guard or
`collection ?? throw Error(...)`, and `x -> e`. Match and `when platform` arms keep `=>`.
Ordinary nullable access and iteration diagnostics still apply. Result propagation remains available.
The LSP keeps only permitted null-handling quick fixes and offers an explicit `var` declaration fix.

```flet
var count: Int = 0;
fun increment(value: Int): Int {
    return value + 1;
}
count = increment(count);
```

## Project-specific dialect

Supply a project-local JSON descriptor with a separate feature, for example:

```json
{
  "schemaVersion": 1,
  "id": "project.rules",
  "version": "0.1.0",
  "features": [{
    "name": "project.strict",
    "validationRules": ["explicit-types", "unused-imports", "must-use-result"],
    "forbiddenSyntax": ["class", "inheritance", "async", "throw", "try", "lambda", "wildcard-import"]
  }]
}
```

Reference that file with `extensions = ["rules.json"]` and enable
`features { project.strict = [declarative] }` in the project block.
Supported syntax restrictions are `class`, `inheritance`, `async`, `throw`, `try`, `lambda`,
`wildcard-import`, `type-first-declaration`, `name-first-declaration`, `nullable-loop`,
`safe-access`, `cast` and `fat-arrow-lambda`. Unknown rule names, unknown syntax names and malformed lists
are configuration errors. Validation features cannot also declare lowering syntax or annotations.

## With the native frog

The native `frog` (the compiler written in Froglet, `Tools/FletSelfHost/Extensions/FletValidationPolicy.flet`)
applies the same profiles as the C# compiler, in `frog check`, `run`, `build` and `test`, with the same codes,
places and messages: `Tools/FletSelfHost/tests/flint.sh` compares the two frogs on every rule and every syntax
restriction, broken and kept. What it does differently:

- It reads `extensions` and `features` in the block format of `project.pad` only, not the line format's `package`
  and `feature` lines; a malformed `features` entry or an unknown permission word is skipped, not FLET1507.
- From a descriptor it reads the id, the version, `froglet`, and each feature's name, permissions,
  `validationRules` and `forbiddenSyntax`, with C#'s messages (FLET1701, FLET1743, FLET1705, FLET1706). It does not
  check dependencies (FLET1703), the minimum Froglet version (FLET1702), `syntaxLevel`, `requiredModules`,
  `incompatibleFeatures`, the size and nesting limits (FLET1740 to FLET1742), nor syntaxes and annotations beyond
  whether a feature declares any.
- A descriptor that is not JSON is FLET1701 in both, but the words after `invalid JSON:` are its own, and so is the
  .NET-style reason of a FLET1706 for a file it cannot read.
- An enabled `std.*` or `froglet.*` feature that no descriptor declares is not FLET1601: the bundled packages are
  not read as descriptors.
- A file that writes std.parallel's `pool` is checked after `pool` is lowered.
- `no-any` reads what an expression alone does not say of its type from the type expected of it: `Ok(1)` where a
  `Result<Int, String>` is declared, returned or taken, `[]` where a `List<Int>` is, the branches of an `if` or a
  `match`, a value of a generic record or enum. When nothing expects a type, only the known half of an `Ok` or an `Err`
  is checked. C# reports `Result<Int, Any>` and `List<Any>` there. An `Any` that the value itself holds is refused by
  both.
- `must-use-result` also refuses a `Result` thrown away by `await save();`, by `defer save();`, by a lambda whose value
  nothing reads (`rows.forEach(row -> save(row))`, or one given where `fun(Row): Void` is expected), and a `Future` of a
  `Result` that nothing awaits. An assignment, `last = save();`, throws nothing away; C# reports it.
- `no-any` does not report the few expressions the C# compiler makes itself: C# reports a `Map<String, Any>`
  parameter passed whole to `print` a second time, at the parameter.

## Limits

This is a strict validation profile on Froglet's existing type system, not Rust semantics.
There is no ownership checking, lifetime guarantee, exhaustiveness redesign or mandatory
`Result` return type for every throwing function. `must-use-result` checks discarded
expression results, not every later use of a stored variable.
Unused-import detection is conservative and name-based: comments and plain string text do
not count, interpolations do; shadowing and homonymous members can retain an import.
Wildcards are not diagnosed as unused (they can instead be forbidden explicitly).
