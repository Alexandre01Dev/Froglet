# Froglet Language for JetBrains IDEs

This frontend-only IntelliJ Platform plugin supports `.flet` files in Rider and other compatible JetBrains IDEs.
It follows the syntax implemented by the current Froglet C# lexer and parser rather than advertising unfinished
design-target features.

Implemented editor features:

- file type registration and a permissive PSI structure for groups and blocks;
- highlighting for implemented keywords, `null`, Boolean/number/string literals, canonical/native type names,
  comments, operators, punctuation, annotations, and invalid characters;
- line and block comment actions;
- brace matching for `{}` and `()`;
- four-space block indentation, continuation indentation for parentheses, and basic operator/punctuation spacing;
- completion for implemented keywords, canonical types, known `game.*` events, standard-library/Core globals,
  top-level functions (including forward declarations), typed parameters, globals, and visible local variables;
- `import`/`export` parsing and highlighting, including simple, grouped (`module.{a, b}`), and wildcard
  (`module.*`) imports, native/source module-path and grouped-selection completion, and completion for exported source
  functions, including propagation of declared imported return types into member completion;
- cross-file navigation, find usages, and rename references for exported source functions; private functions remain
  visible only inside their declaring file;
- conservative module diagnostics for invalid or nested imports/exports, missing/private symbols, duplicate exports,
  grouped/wildcard conflicts, empty groups, source cycles, and executable top-level code in imported modules;
- class and `this` syntax with PSI declarations for classes and fields, class names in type completion, allocating
  zero-argument constructor completion, and field/method completion for `this`, explicitly typed values, and values
  inferred from a constructor call;
- navigation, find usages, and rename for classes, fields, methods, constructor calls, type references, and direct
  member references where the receiver class can be determined;
- conservative class diagnostics for duplicate classes/members, unsupported class members, non-literal field
  defaults, unknown members, constant-field assignment, and constructor arguments;
- type-aware completion for the exact implemented `String` and `Sprite` members, including signatures and
  real-time/allocation status;
- conservative `Add inferred type annotation` intentions for literal and `createSprite(...)` initializers.

## Build and test

The plugin targets Rider/IntelliJ Platform build 253 and Java 21. To use an installed Rider and avoid downloading an
IDE distribution:

```bash
cd Editors/JetBrains
export JAVA_HOME="$HOME/Applications/Rider.app/Contents/jbr/Contents/Home"
./gradlew test buildPlugin -PlocalIdePath="$HOME/Applications/Rider.app"
```

Without `localIdePath`, the build downloads Rider 2025.3. Generated language metadata is checked as part of `check`.
Regenerate it after changing `Editors/Language/froglet-language.json`:

```bash
cd ../..
node Editors/Language/generate.mjs
```

The installable plugin archive is written under `Editors/JetBrains/build/distributions/`.

## Install in Rider or IntelliJ IDEA

1. Open **Settings/Preferences > Plugins**.
2. Select the gear menu and **Install Plugin from Disk...**.
3. Choose the ZIP file from `Editors/JetBrains/build/distributions/` without extracting it.
4. Restart the IDE when prompted, then open a `.flet` file.

## Current limits

The plugin does not call the C# compiler for live diagnostics, and the Froglet compiler remains authoritative.
Because an IDE project does not currently declare which `.flet` file is the runtime entry file, source imports use a
safe discovery heuristic: prefer an ancestor containing `main.flet`, then try ancestor directories up to the project
root. This preserves entry-directory anchoring for the conventional layout and transitive imports, but projects with
a differently named entry file and ambiguous duplicate module trees may require opening the entry directory as the
project root. Exact native qualified paths take precedence over source lookup.

Navigation and rename cover top-level Froglet functions, source import symbols, classes, and direct class-member
references with a known receiver. Built-in/native imports have completion but no source navigation target. The parser
remains intentionally recovery-oriented, and editor diagnostics are conservative rather than a replacement for
compiler analysis.

Classes follow the currently implemented subset: they are entry-module declarations with `var`/`const` fields,
literal field defaults, methods, `this`, and allocating zero-argument constructors. Instances are reference values and
class equality uses identity semantics. There is no `new`/`init`, custom constructor, inheritance, static member,
class import/export, or class declaration in an imported source module. Constructors are struck out by completion in
real-time callbacks, but the plugin does not yet reproduce every compiler real-time data-flow diagnostic.

Untyped values that cannot be traced to literals, known calls, or zero-argument class constructors remain `Any`.
Casts, type guards, generics, import aliases, re-exports, package manifests, qualified calls, String interpolation,
and native property assignment are not supported.
