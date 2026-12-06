# froglet.lowering

The two lowering handlers built into Froglet: `froglet.lowering.lazyInstance`, which gives a class a lazily created
`Instance()`, and `froglet.lowering.generateEquality`, which writes `equals` and `hashCode` from a type's fields. A
language-extension package names them in its features; what they generate is ordinary Froglet.

## Use it

It is used by language-feature packages and never imported: it has no module, and no file includes it. A JSON
language-extension package (`froglet-package.json`) refers to a handler by id and version, from a syntax's lowered
declaration (`"handlers": [...]`) or from an annotation (`"handler": {...}`). Both handlers need the `compiler`
permission, so the feature asks for it and the project grants it.

An excerpt of a feature in a package's `froglet-package.json`:

```json
{
  "name": "example.annotations",
  "permissions": ["declarative", "compiler"],
  "annotations": [
    {
      "name": "GenerateEquality",
      "targets": ["class", "struct"],
      "handler": { "id": "froglet.lowering.generateEquality", "version": "1.0" }
    }
  ]
}
```

The project installs the package and grants the feature:

```froglet
project game {
    include std
    extensions = ["ext/shortcuts"]
    features { example.annotations = [compiler] }
}
```

and a source file activates it:

```froglet
use example.annotations;

@GenerateEquality
class Position {
    Int x;
    Int y;
}

Position first = Position();
first.x = 3;
first.y = 4;
Position second = Position();
second.x = 3;
second.y = 4;
print(first == second, first.hashCode() == second.hashCode());   // true true
```

## The handlers

| Id, version | Generates |
|---|---|
| `froglet.lowering.lazyInstance` 1.0 | on a class or struct: a private nullable static field and a static `Instance()` that constructs the type once and returns that same instance afterwards; the constructor stays public |
| `froglet.lowering.generateEquality` 1.0 | `equals(other)`, comparing every declared instance field with `==` (true when there are none), and `hashCode()`, folding the Int fields as `hash * 31 + field` (0 when there are none) |

`generateEquality` refuses a type that already declares `equals` or `hashCode` (FLET1714): remove the handwritten
hooks or the annotation.

## The rules around them

- A host registers handlers explicitly, by id: `frog`, the language server and the debugger register these two. A
  package can name a handler, never bring one.
- A manifest that names an unknown handler, an incompatible version, or a handler its feature is not authorized for
  is FLET1715.
- Handlers build standard Froglet nodes through an origin-anchored factory; they cannot touch the lexer, the parser,
  the type checker or any backend.

The spec, §15.1, describes features, packages and lowering in full.

## Capability

None.

## Where it runs

At compile time, before any backend: the lowered tree is standard Froglet, and no backend knows the extension. As a
`kind feature` package it has no tiers of its own. Its C# types are `Froglet.Extensions.FletLazyInstanceLoweringHandler`
and `Froglet.Extensions.FletGenerateEqualityLoweringHandler`.
