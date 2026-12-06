# Design: a language workbench for Froglet

Status: design. A prototype of part of it is on main since 1faa9c3; what that code accepts and does is the
reference, [`LANG-WORKBENCH.md`](LANG-WORKBENCH.md). Everything else here is planned, not built.
Branch of the prototype: `feat/lang-workbench`, cut from `origin/main` 0cac34d.

## 1. What this is

A *language workbench* lets someone declare a language as **data** and get, from that declaration alone:

- a **parser** (with error recovery, so an editor can work on broken text);
- a **translation** of every file of the language into **typed Froglet**, which the existing compiler and its four
  backends (VM, IL, C, web) take as they take any Froglet module;
- **editor support** through the Froglet language server: colours, syntax and type errors, outline, folding,
  completion, go-to-definition, references, rename, hover and (optionally) formatting.

A declarative language package brings no code: frog and `froglet-lsp` interpret the declaration. For what a
declaration cannot say, a language author writes a **translator in Froglet** with `std.lang`, compiled to WASM and
run in a sandbox (§7.3, §8); the same library also writes compilers to other outputs (WGSL, CSS, bytecode). The
three levels share one contract, the lowered document (§4), so the editor support is derived the same way for all.

### 1.1 Why it fits Froglet

Froglet already has the three pieces a workbench generalises, each written by hand for one language:

| Piece | Today, by hand | Generalised here |
|---|---|---|
| Lowering a syntax inside Froglet to ordinary Froglet tokens, the parser and backends never seeing it | `.fletx` markup: `Lexer.Markup.cs` reads a tag where an expression may start and queues tokens that call `std.ui`; the tokens of each `{expression}` are the source's own (branch `feat/fletx-moss`) | **embedded syntax** (§5.2) |
| A non-Froglet file becoming a typed Froglet module through `include "x.moss" as s` | `Froglet.Moss/MossSourceModuleProvider.cs` answers `FletSourceModuleResult.SuccessSource(source, …)`, a module compiled like any other (branch `feat/fletx-moss`) | **whole-file language** (§5.1) |
| A language known to the editors and the server from a manifest that brings no code | `Editors/Languages/<id>/language.json`, `registry.schema.json`, the `declarative` analyzer (words and delimiters only), `frog new language` (`Tools/FrogCli/LanguagePackageTemplate.cs`) | `analyzer: "workbench"`: the manifest points at a grammar, and every LSP feature is derived (§6) |

The workbench is the same machinery with the language-specific parts moved into a declaration.

### 1.2 Goals

1. A language is declared in one file, read by frog and by the server, never compiled into either.
2. Every LSP feature has a stated source in the declaration (§6). A feature the declaration says nothing about is
   absent, not guessed.
3. The output is ordinary, typed Froglet. Types, capabilities (`forbid net`), backends and the debugger apply to it
   unchanged. `frog lower file.dlg` prints it: what a language does is always readable as Froglet, by a developer, by
   someone who guides an AI, and by an AI.
4. Positions survive the translation: an error in the generated Froglet is reported at the right place in the
   source file, through a source map.
5. A language package cannot do anything a Froglet package could not do. Its generated code is held to the
   project's capabilities like the project's own.

### 1.3 Non-goals

- Type systems other than Froglet's. A language's static meaning is the type of its translation, plus name binding
  and a small set of declared checks (§9.4).
- Projectional editing (MPS). Files stay text, diffable, writable by an AI.
- Running language-author code inside frog or the server unconfined (Racket `#lang`, Langium's scope providers in
  TypeScript). Author code exists only as a Froglet translator in the sandbox (§8).
- Self-hosting the Froglet compiler (§8.6).
- Replacing `.fletx` or MOSS on day one. Both could later be redeclared on the workbench (§10); the prototype does
  not touch them.

## 2. Vocabulary

| Term | Meaning |
|---|---|
| declaration | the `.fgram` file of a language (§3) |
| language package | a frogpkg package with a `languages/<id>/` folder: `language.json`, the `.fgram`, an optional Froglet runtime module, a test corpus |
| source file | a file written in the declared language (`tavern.dlg`) |
| CST | the concrete syntax tree the interpreted parser builds: every node keeps its span, every token its trivia |
| lowering | the translation of a CST into Froglet text, by templates (§3.6) |
| hole | a place in the source where Froglet is written directly (`{debt}` in a dialogue line); its tokens are the source's own |
| glue | Froglet text a template adds (`__dlg.say(`); it has no source text of its own |
| source map | for each span of generated Froglet, the source span it comes from, and whether it is verbatim or glue (§4) |
| lowered document | the one artefact both frog and the server consume: CST + bindings + Froglet text + source map + diagnostics (§4) |
| translator | a Froglet module written with `std.lang` that produces a lowered document; compiled to WASM for a package (§8) |
| quote | `froglet expr { … ${x} … }`: Froglet code as a structured, position-carrying value, built by a translator (§8.2) |

## 3. The declaration format (`.fgram`)

### 3.1 Where it lives

A registry entry gets a new analyzer value and a pointer to the grammar:

```json
{
  "$schema": "../registry.schema.json",
  "schemaVersion": 2,
  "id": "dialogue",
  "kind": "language",
  "displayName": "Dialogue",
  "match": { "extensions": [".dlg"] },
  "analyzer": "workbench",
  "workbench": { "grammar": "dialogue.fgram" },
  "grammar": { "kind": "generated", "generator": "workbench" }
}
```

- `analyzer: "workbench"` is added to the enum; `workbench.grammar` names a file in the same folder.
- `schemaVersion` becomes 2 only for entries that use the workbench (the schema forbids unknown properties, so a
  version-1 reader must refuse such an entry rather than half-read it, as the schema already promises). Version-1
  entries stay valid unchanged.
- `grammar.generator: "workbench"` lets `Editors/Language/generate.mjs` write a TextMate grammar from the
  declaration's tokens and modes (§6.1), so editors colour before the server answers.

Recommendation: a **separate `.fgram` file**, not a section of `language.json`. Grammars are long, need comments,
and read badly as JSON strings. The `.fgram` file uses the block style the user chose for `project.pad` (DECISIONS,
05/12): Froglet-shaped blocks that hold only data. `.fgram` is itself a registry language (declared, of course, by a
`.fgram` file, with a hand-written bootstrap reader), so writing a language gets colours, errors and completion.

### 3.2 Overall shape

```
language dialogue {
    version  = "0.1.0"
    froglet  = "0.1"
    forms    = module            // module | embedded | module, embedded  (§5)
    start    = Script
    runtime  = "runtime/dialogue.flet"   // optional: ordinary Froglet the templates call
}

tokens { … }        // §3.3
mode string { … }   // §3.3, any number
rules { … }         // §3.4, with binding (§3.5) and node annotations (§3.7)
lower { … }         // §3.6
layout { … }        // optional, §3.8
checks { … }        // optional, §9.4
```

Each block is closed and every key is known: an unknown key is an error with its position, as for `project.pad`.

### 3.3 Tokens and lexer modes

```
tokens {
    skip    ws      = /[ \t]+/
    skip    comment = /#[^\n]*/            as comment
    token   NEWLINE = /\r?\n/
    token   NAME    = /[A-Z][A-Za-z0-9_]*/ as type
    token   IDENT   = /[a-z_][a-z0-9_]*/   as variable
    keywords "scene" "end" "choice" "dialogue" as keyword
    token   ARROW   = "->"                 as operator
    token   COLON   = ":"
    token   LPAREN  = "("                  push froglet.parameters until ")"
    token   RPAREN  = ")"
    token   QUOTE   = "\""                 push string
}

mode string {
    token   TEXT    = /[^"{}\\\n]+/        as string
    token   ESCAPE  = /\\["{}\\n]/         as string.escape
    token   LBRACE  = "{"                  push froglet.expression until "}"
    token   RBRACE  = "}"
    token   QUOTE   = "\""                 pop
}
```

- **Patterns** are either literal strings or regular expressions from a *linear* subset: classes, alternation,
  repetition, no backreferences, no lookaround. They are compiled with .NET's `RegexOptions.NonBacktracking`, so a
  pattern cannot take more than linear time on any input. Each pattern is at most 256 characters.
- **Longest match**, then declaration order, as most lexers; `keywords` win over an identifier pattern of the same
  length.
- **`as <type>`** is the semantic-token type: one of the standard LSP types (the registry's `standardTokenType`) or
  one the entry declares in `semanticTokenTypes`, with an optional modifier after a dot.
- **Modes** are a stack: `push m` enters mode `m` after the token, `pop` returns. This is what markup-like
  context switches need (inside a string, inside a tag, inside an attribute value). The stack depth is capped (64).
- **`push froglet.<entry>`** hands the text to Froglet's own lexer and parser from that point, for one
  `expression`, `type`, `parameters`, `statements` or `block`, `until` a closing token at nesting depth zero;
  that closing token is then lexed in the current mode (`RBRACE`, `RPAREN` above).
  Those tokens are Froglet's, kept at their own positions: this is exactly how a `.fletx` hole is read today
  (`ScanHole` with a sub-lexer), made general.
- The lexer records, at each line start, its mode stack. A change re-lexes from the first changed line until the
  mode stack at a line start matches the one recorded before the change (§9.3).

### 3.4 Grammar: PEG with recovery

```
rules {
    Script   = header:Header scenes:Scene* EOF
    Header   = "dialogue" name:IDENT "(" params:froglet.parameters ")" NEWLINE
    Scene    = "scene" name:IDENT NEWLINE lines:Line* "end" NEWLINE?
    Line     = Say / Choice / NEWLINE
    Say      = speaker:NAME COLON text:Text NEWLINE
    Choice   = "choice" label:Text ARROW target:IDENT NEWLINE
    Text     = QUOTE parts:(TEXT / ESCAPE / Hole)* QUOTE
    Hole     = LBRACE value:froglet.expression "}"
}
```

- **PEG semantics**: ordered choice `/`, sequence, `*`, `+`, `?`, `&` and `!` lookahead, grouping. Labels
  (`name:IDENT`) name children for binding, lowering and outline. A quoted literal is the token with that text,
  which must be declared in a mode the rule can be reached in (checked at load).
- **Packrat memoisation**: linear time in the input for a given grammar, at the cost of memory (§9.3).
- **Left recursion is refused** when the declaration is loaded, with the cycle named. Expression languages use an
  operator table instead:

  ```
  Expr = operators Primary {
      left  "||"
      left  "&&"
      left  "==" "!="
      left  "+" "-"
      left  "*" "/"
      prefix "!" "-"
  }
  ```

  (precedence climbing over `Primary`, lowest first).
- **Error recovery**, declared, never inferred:
  - `recover Line until NEWLINE`: when `Line*` cannot match at a position, skip tokens up to and including the next
    `NEWLINE`, make an `error` node of them, report one diagnostic, continue the loop;
  - `recover Scene until "end"`: the same for a block;
  - `expect "end"`: a missing literal is *inserted* (an empty, zero-width token marked missing) when the rest of
    the sequence then matches, as Roslyn does; the diagnostic says what was expected.
  - Without a `recover` rule, the parse fails at the **farthest failure position**, and the diagnostic lists the
    tokens expected there (the standard PEG error report).
- Every rule that is not a single token becomes a CST node named after the rule; `node` annotations (§3.7) decide
  what the editor sees.

### 3.5 Name binding: `define`, `ref`, `scope`

Annotations after a rule, using its labels:

```
rules {
    Script = header:Header scenes:Scene* EOF   @scope(file)
    Scene  = "scene" name:IDENT …       @define(scene, name, in: file, unique)
    Choice = "choice" label:Text ARROW target:IDENT NEWLINE
                                        @ref(scene, target)
}
```

- **Kinds** are namespaces: a `scene` named `intro` and a `variable` named `intro` do not collide.
- **`@scope(name)`** opens a scope at the node; scopes nest along the tree. `in:` places a definition in an
  enclosing named scope rather than the innermost one (a scene is visible in the whole file).
- **Resolution** is by two passes: all definitions of a file first, then references, so forward references work
  (a choice may jump to a scene declared below). `@ref(kind, label, ordered)` asks for definitions before the use
  only (a local variable).
- **`unique`** makes a second definition of the same kind and name in the same scope an error at the second one,
  with a related location at the first.
- **`export`**: `@define(scene, name, export)` makes the name visible to other files through the generated module
  (§5.1); a `ref` may then be qualified (`other.intro`) if the grammar allows a dotted name there.
- An unresolved reference is a diagnostic at the reference ("no scene named `outsde`; did you mean `outside`?",
  by edit distance over the names of that kind in scope).

This is a deliberately small slice of scope graphs (Spoofax's NaBL2/Statix): lexical scopes, kinds, ordered or
unordered visibility, exports. It does not do imports with renaming, type-dependent member lookup or overloading:
those belong to the Froglet inside holes, which the Froglet compiler resolves.

### 3.6 Lowering: templates with typed holes

Each rule that produces Froglet has a template. Templates are text with **splices**:

```
lower {
    Script = """
        // Generated from {file.name} by the dialogue language. Do not edit.
        include "{runtime}" as __dlg;

        export enum {header.name:pascal}Scene { {each scenes.name sep ", "} }

        export fun {header.name}({header.params}): __dlg.Dialogue {
            const d = __dlg.Dialogue("{header.name}");
            {each scenes}
            return d;
        }
    """

    Scene = """
        d.scene({Script.header.name:pascal}Scene.{name}, [
            {each lines sep ",\n"}
        ]);
    """

    Say    = "__dlg.say(\"{speaker}\", {text: String})"
    Choice = "__dlg.choice({label: String}, {Script.header.name:pascal}Scene.{target})"
    Text   = "{each parts sep \" + \" or \"\\\"\\\"\"}"
    TEXT   = "\"{escape(text)}\""
    ESCAPE = "\"{escape(unescape(text))}\""
    Hole   = "str({value})"
}
```

Splices:

| Splice | Meaning |
|---|---|
| `{label}` | the lowering of the child with that label (a token's text when it is a token) |
| `{label: Type}` | the same, and the generated Froglet there **must have this Froglet type**: the template compiles a type check around it, and a mismatch is reported at the child's source span as "expected `String`" |
| `{label:pascal}`, `{label:camel}`, `{escape(label)}`, `{unescape(label)}` | fixed, total transformations of a token's text (case conversion; Froglet string escaping, `$` included so that text never becomes `${…}` interpolation; backslash escapes decoded); no user-defined functions |
| `{each label sep "…"}` | the children of a repeated label, lowered and joined; `or "…"` when there are none; `{each label.child …}` takes one labelled child of each |
| `{? label "…"}` | text only when an optional child is present |
| `{Rule.path}` | a labelled descendant of the nearest ancestor of that rule (`{Script.header.name}`) |
| `{file.name}`, `{runtime}` | the file's base name, the runtime module's path |

Properties the interpreter guarantees when it loads a declaration:

- **Termination and size**: a template can only splice the node's children or ancestors' tokens, each child is
  lowered once, so the output is linear in the input. A cap (16× the input, at least 1 MB) turns a runaway into a
  diagnostic instead of memory pressure.
- **Holes stay verbatim**: a `froglet.*` child is copied token by token, positions kept, as `.fletx` keeps the
  tokens of each `{expression}`. Errors inside a hole point at the user's own text.
- **Names**: a token spliced where Froglet expects an identifier must match Froglet's identifier rule and not be a
  keyword; otherwise it is a diagnostic at the token ("`end` cannot be a scene name: it is a Froglet keyword"),
  never broken Froglet. Glue names start with `__` (`__dlg`), which user code cannot declare, as `__ui` today.
- **Typed output**: the generated module is compiled with the project. If glue is ill-typed for every input, that
  is a bug of the language, which its corpus must catch (§11); the diagnostic says so ("in the lowering of rule
  `Choice`") instead of blaming the user.

Lowering is **syntax-directed**: it cannot choose glue from a hole's type. `.fletx` does that in
`BytecodeCompiler.Ui.cs` (`fx_c` becomes `fx_cS`, `fx_cN`…). A workbench language achieves it by calling a runtime
function with disjoint overloads, or not at all (§9.4).

### 3.7 Node annotations: outline, folding, symbols

```
rules {
    Scene = …  @node(outline: name, symbol: namespace, fold)
    Say   = …  @node(outline: speaker, symbol: string, detail: text)
}
```

- `outline: label` shows the node in the document outline, named by that child's text; `symbol:` picks the LSP
  `SymbolKind`; `detail:` adds a grey second text.
- `fold` makes the node a folding range when it spans more than one line. Comment tokens on consecutive lines fold
  as one range without annotation.
- Nodes without `@node` exist in the CST (for selection ranges and lowering) but not in the outline.

### 3.8 Layout hints (optional)

```
layout {
    indent  Scene.lines
    newline after NEWLINE
    space   around ARROW
    space   after COLON
    none    inside Text
    blank   between Scene
}
```

The formatter rewrites only the trivia between tokens, from these rules; tokens are never added, removed or
reordered, and holes are formatted by Froglet's own formatter when there is one. Without a `layout` block the
language has no formatter: the server does not advertise formatting for it.

## 4. The lowered document

Both frog and the server call one function:

```
LoweredDocument Lower(LanguageDeclaration language, SourceText text, LowerOptions options)
```

`LoweredDocument` holds:

- the tokens (with modes and semantic types) and the CST, error nodes included;
- the binding table: every definition (kind, name, span, scope, exported or not) and every reference with its
  target or its failure;
- the generated Froglet text (null when parsing failed beyond recovery);
- the **source map**: ordered segments `(generatedSpan, sourceSpan, Verbatim | Glue, node)`. A verbatim segment
  maps offsets one to one (holes, spliced names); a glue segment maps every offset in it to its node's span;
- the diagnostics of each stage, already in source coordinates.

Mapping rules:

- generated → source (diagnostics, hover results, definition targets): the innermost segment containing the offset.
  A verbatim one gives the exact source offset; a glue one gives its node's span, so "this argument is not a
  String" on glue lands on the whole `Say` line rather than on nothing.
- source → generated (completion, hover and definition requests inside holes): only verbatim segments have an
  inverse; a request elsewhere is answered from the CST and the binding table (§6).

The workbench result travels through the existing provider interface, extended by one field:
`FletSourceModuleResult.SuccessSource(source, styleSheet, isStyleModule)` (from `feat/fletx-moss`) gains a
`FletSourceMap? sourceMap`. `SourceModuleGraph` uses it when it reports the module's diagnostics, so `frog build`
and the server agree on positions. MOSS can adopt the same field later.

## 5. Two forms of a language

### 5.1 Whole-file language (the `.moss` form)

A file of the language **is** a Froglet module:

`tavern.dlg`:

```
dialogue tavern(name: String, debt: Int)

scene intro
    Barkeep: "Welcome, {name}!"
    Barkeep: "You owe me {debt} coins."
    choice "Pay" -> pay
    choice "Leave" -> outside
end

scene pay
    Barkeep: "Thanks, {name}."
end

scene outside
end
```

`main.flet`:

```
include "tavern.dlg" as tavern;
const d = tavern.tavern("Ada", 3);
d.play(tavern.TavernScene.intro);
```

- `include "x.dlg" as t` finds the provider by extension, as for `.moss`. One provider class, `WorkbenchSourceModuleProvider`, serves every workbench language; it claims the extensions of the registry entries visible to the
  project (shipped, workspace `.froglet/languages`, and `.frog/packages/<package>/languages`).
- The generated module's exports are the alias's members; its types (`TavernScene`) are Froglet's types, so
  `tavern.TavernScene.intro` completes and checks in Froglet code like any other.
- Errors inside the `.dlg` file are reported in it (through the source map), not at the `include` line; the
  include line gets one summary diagnostic, as for a failing MOSS file.
- A whole-file language may be the entry of a build only through a Froglet file that includes it: a language does
  not define `main`.

### 5.2 Embedded syntax (the `.fletx` form)

The language extends Froglet's own syntax at declared **entry points**, lowered in the lexer to ordinary tokens,
the parser and the backends never seeing it, exactly as `Lexer.Markup.cs` does for markup:

```
language dialogue {
    forms = module, embedded
    embed expression starts "dialogue" "{"  as Script.Body
}
```

```
// game.flet
use syntax dialogue;

fun tavern(name: String): Dialogue {
    return dialogue {
        scene intro
            Barkeep: "Welcome, {name}!"
        end
    };
}
```

- **Entry points**: `embed expression` (where a Froglet expression may start) or `embed declaration` (at the top
  level of a module), with the token sequence that starts it. The sequence must not already start a valid Froglet
  construct at that position: a Froglet keyword or punctuation cannot be claimed, and a contextual word must be
  followed by a token that Froglet does not allow after an identifier there (`dialogue {` qualifies, `dialogue (`
  does not). frog checks this when the declaration is loaded, against Froglet's grammar facts.
- **Lowering** produces Froglet *tokens* spliced into the stream, glue positioned at the start of its node and
  holes kept at their own positions, the same `EnqueueInOrder` discipline as markup. The source map is then
  implicit: each token knows its source position, and glue tokens are recognised as in markup
  (`source.GetText(token.Span) != token.Text`).
- **Activation**, in order of precedence:
  1. the file's extension, through a registry variant: `{ "kind": "variant", "base": "froglet", "match":
     { "extensions": [".flet-dlg"] }, "options": { "syntaxes": ["dialogue"] } }` (the `options` object gains
     `syntaxes`, a list of language ids);
  2. a `use syntax dialogue;` line before any declaration of the file: visible to the lexer before parsing, since
     it can only appear at the top. Several are allowed;
  3. the project: `syntax { dialogue for "src/story/**.flet" }` in `project.pad` (Docs/MANIFEST.md). A project
     still on `froglet.fletproj` (read with FLET1523 until its end of support) gets no syntax line there: the
     project block is where new settings go.
- **Conflicts**: two active syntaxes claiming the same entry sequence is an error at the activation site; there is
  no priority order to learn.
- The same declaration may offer both forms: the embedded form lowers `Script.Body` (scenes) to an expression; the
  whole-file form lowers `Script` to a module.

## 6. Where each LSP feature comes from

The server gets one analyzer, `WorkbenchDocumentAnalyzer : IDocumentLanguageAnalyzer`, beside `MossDocumentAnalyzer`
and `DeclarativeDocumentAnalyzer` in `LanguageAnalyzers.DefaultAnalyzers()`. It lowers the document (cached by
version), and answers each request from the lowered document. For an embedded syntax inside a Froglet file the
Froglet analyzer stays in charge and asks the workbench about the spans that are not Froglet.

| Feature | Derived from | How |
|---|---|---|
| Colouring (semantic tokens) | `tokens` / `mode` (`as type`) + bindings | each token's declared type; an identifier that is a definition gets the `declaration` modifier and its kind's type; tokens inside holes are coloured by Froglet's `SemanticTokenBuilder` |
| Colouring before the server (TextMate) | `tokens` / `mode` | `generate.mjs` writes `<id>.tmLanguage.json`: each mode becomes a `begin`/`end` pair keyed on its `push`/`pop` tokens, each token a `match` with a scope derived from its type; `push froglet.*` embeds `source.froglet` |
| Syntax errors | parser | lexer errors (a character no pattern matches), recovered errors, farthest-failure "expected …" lists |
| Name errors | `@define` / `@ref` | unresolved and duplicate names, with suggestions |
| Type errors | the generated Froglet | the generated module is compiled with the project; each diagnostic is mapped back (§4). Errors in holes are exact; errors in glue fall on their node |
| Domain errors | `checks` (§9.4) | declared, bounded checks only |
| Outline (document symbols) | `@node(outline:, symbol:, detail:)` | nested as the CST |
| Folding | `@node(fold)`, comment runs, mode spans | multi-line nodes; a `push`/`pop` mode region spanning lines folds too |
| Selection range | CST | node ancestry at the cursor |
| Completion: keywords and punctuation | parser | parse the text up to the cursor with recovery and take the **expected set** at the cursor (PEG's set of terminals tried at the farthest position): its literal tokens (`scene`, `choice`, `->`) are offered |
| Completion: names | `@ref` | when an expected terminal is a token that a `@ref(kind, …)` can bind at this point, offer the names of that kind in scope (with their outline detail) |
| Completion: inside holes | source map + Froglet analyzer | map the cursor into the generated module (verbatim segment) and ask `FrogletAnalyzer` for completion there; Froglet members, locals of the template's scope (`name`, `debt`) and `std` come back as for any Froglet file |
| Go to definition | `@ref` → `@define` | inside a hole: Froglet's definition, mapped back if it lands in generated code (a parameter declared in the `dialogue` header) |
| References | binding table, plus the workspace's Froglet references to exported names (through the generated module's source map) | |
| Rename | binding table | the new name is checked against the token's pattern, Froglet's identifier rule when it reaches generated code, and conflicts in its scope; Froglet files that use an exported name are renamed with it |
| Hover | bindings + generated types | on a reference: the definition's kind, name and the comment just above it; on a node whose template declares a typed result: that Froglet type; inside a hole: Froglet's hover |
| Signature help | holes only | forwarded to Froglet |
| Formatting | `layout` (optional) | §3.8; absent without it |
| Code actions | name errors | "did you mean", "create scene `x`" (inserts a `Scene` built from the rule's literal tokens and a placeholder) |

Today the server has completion, hover, definition, type definition, document symbols, semantic tokens,
references, rename and signature help (`Program.cs`). Folding ranges, selection ranges, formatting and code actions
do not exist for Froglet yet: the workbench adds the handlers, and Froglet can use them afterwards.

## 7. Safety

### 7.1 Declarations are data

- frog and the server **interpret** the `.fgram` file; nothing in it is compiled into them or run. This keeps the
  registry's promise ("a manifest is data: it names one of the analyzers compiled into the server, it never brings
  code").
- Every construct has a bounded cost, checked when the declaration loads or enforced while it runs:
  linear regular expressions (`NonBacktracking`), packrat parsing (linear time for a grammar), no left recursion,
  a mode-stack cap, a recursion-depth cap for the parser (deep nesting becomes a diagnostic, not a stack overflow),
  the output cap of §3.6, a size cap on the declaration itself (rules, tokens, template text), and the server's
  existing 2 MB limit per document.
- A declaration that breaks a rule is refused as a whole with its diagnostics, in the `.fgram` file and in the
  `frog add` that brought it.

### 7.2 Capabilities apply to the generated Froglet

- The generated module is a module of the **language package**, compiled under its capabilities, as any Froglet
  package is held to its own (`SourceModuleGraph`'s capability pass). The language's runtime module likewise.
- The project's `forbid` lines (branch `feat/caps-forbid`: `forbid net fs`, `forbid module std.process`,
  `forbid package x`) apply to it like to any dependency.
- Because templates are data, the set of modules a language's output can reach is **known without running
  anything**: the `include` and `import` lines of its templates and of its runtime. `frog add` refuses a language
  whose templates or runtime reach a forbidden capability, before download as for other packages, with the
  dependency chain in the message.
- Holes carry the *user's* Froglet, which is the user's project code: it has the project's rights, no more, since
  it is compiled as part of the generated module of a package that the project included. The rule is the
  intersection: generated code may use what both the language package declares and the project allows.
- `frog lower <file>` prints the generated Froglet (and `--map` the source map), so nothing a language does is
  hidden.

### 7.3 The escape hatch: a sandboxed WASM translator

For what the declarative form cannot express (§9), a language may ship a **translator** instead of, or after, the
declarative lowering. The translator is written in Froglet with `std.lang` and compiled by frog (§8.3); the package
carries the `.wasm` and its Froglet source, so a reviewer reads Froglet, not a binary:

```
language weird {
    translator = "translator/weird.wasm"      // built by `frog build --translator translator/weird.flet`
}
```

- **Contract**: one pure function, bytes in (the source text, the options), bytes out: the same `LoweredDocument`
  as §4 (tokens with types, a CST with node kinds and outline data, definitions and references, Froglet text, the
  source map, diagnostics). Because its output has the same shape, **every LSP feature is derived exactly as for a
  declarative language**; the translator never talks to the editor.
- **Sandbox**: no imports at all (no WASI, no files, no network, no clock, no random, no threads); linear memory
  capped (64 MB); **fuel**-limited instructions per call; NaN canonicalisation and no relaxed-SIMD, so results are
  deterministic across machines (the same rule the modding decision of 05/12 sets for mods: same result on every
  runtime).
- **Supply chain**: the SHA-256 of the module and of its Froglet source are pinned in `frog.lock` next to the
  package's signature; a changed hash is a refusal, not a warning. frogpkg rebuilds the `.wasm` from the source at
  publication and refuses a package whose shipped module differs (a reproducible build, so the binary is the
  source). The translator's output is still ordinary Froglet held to §7.2.
- **Runtime**: one embedded WASM engine with fuel metering (Wasmtime through its .NET binding, or a managed
  interpreter where native code cannot load). Where no engine is available, the translator's Froglet source runs on
  the Froglet VM under an instruction budget with no host module registered: as confined, and with the same
  results, as the modding decision's automatic fallback to the VM. There is never a fallback that runs it
  unconfined.
- A translator is opt-in at the project level (`allow translators` in `project.pad`, off by default), so a
  project can stay with declarative languages only.

## 8. Compilers written in Froglet

Grammars and templates stop where §9 says. Beyond that line, a language author should not need Rust, C# or C: the
tool is Froglet itself, at three levels designed with the declarative workbench, not after it.

| Level | The author writes | Runs | Editor support | Safety |
|---|---|---|---|---|
| 0. Declarative (§3) | a `.fgram` | interpreted by frog and the server | derived (§6) | data only (§7.1) |
| 1. `std.lang` (§8.2) | a Froglet translator | the VM while it is developed | derived from what the parser recorded | compiled with no capability at all |
| 2. Sandboxed (§8.3) | the same translator, built | WASM in the sandbox (VM under budget as fallback) | derived, identical | §7.3 + no capability |
| 3. Other outputs (§8.4) | a translator that also emits WGSL, CSS, bytecode… | as level 2 | derived, plus mapped positions in the outputs | frog writes the files, never the translator |

Every level produces the same lowered document (§4). The editor, the corpus tests (§11) and `frog lower` never
know which level made it. Levels mix: a `.fgram` may keep its `tokens` and `mode` blocks (so editors colour from
the TextMate grammar before the server answers) and hand parsing and lowering to a translator; the translator's
lexer is then configured from those blocks.

### 8.1 What today's Froglet gives a compiler writer

Checked against the guide (`Docs/guide/index.html`) and the spec:

- closed enums with positional payloads and **exhaustive `match`** (`enum Expr { Num(Int), Add(Expr, Expr) }`,
  `match (e) { Expr.Num(n) => …, Expr.Add(a, b) => … }`): syntax trees and their walks;
- **`Result<T, E>`** with `Ok`, `Err`, exhaustive patterns and **`?`** propagation (under an explicitly annotated
  `Result` return): parsers that stop at the first error of a production without nested `if`s;
- classes, `List`, `Map`, closures, string interpolation.

Not there yet, and shaping the design: user-defined generic types (planned; the C backend also refuses generic
functions, as `fletx-moss` found), records (planned), narrowing after `match`. So `std.lang` is **monomorphic**: one
`Node` type, one `Token` type, one `Code` type, `Result<Node, Diag>` with the built-in `Result`. No parser
combinators over `T`; plain recursive-descent functions, which read better to the second audience anyway.

### 8.2 Level 1: `std.lang`

A library module of the standard library, Froglet source carried by the compiler as `std.ui` is
(`StandardUiSource.cs`), so it is the same on every backend, WASM included.

**Lexing** from a token table, the `.fgram` `tokens` and `mode` blocks as data (or built in code):
`lang.Lexer(table).tokens(input)`. The same linear-pattern rule applies (§3.3).

**Parsing**, recursive descent over a `lang.Parser`:

```
include std.lang as lang;

fun choice(p: lang.Parser): Result<lang.Node, lang.Diag> {
    const start = p.mark();
    p.expect("choice")?;
    const label = text(p)?;
    p.expect("->")?;
    const target = p.name()?;           // an IDENT token
    p.ref("scene", target);             // binding: definition, references, rename, completion
    p.expect(lang.NEWLINE)?;
    return Ok(p.node("Choice", start, [label, lang.leaf(target)]));
}

fun scene(p: lang.Parser): Result<lang.Node, lang.Diag> {
    const start = p.mark();
    p.expect("scene")?;
    const name = p.name()?;
    p.define("scene", name, scope: "file", unique: true);
    p.expect(lang.NEWLINE)?;
    var lines: List<lang.Node> = [];
    while (!p.at("end") && !p.atEnd()) {
        match (line(p)) {
            Ok(node) => lines.add(node),
            Err(problem) => p.recover(problem, lang.NEWLINE)   // reports, skips past the next NEWLINE
        };
    }
    p.expect("end")?;
    const node = p.node("Scene", start, lines);
    p.outline(node, name, lang.Symbol.Namespace);
    p.fold(node);
    return Ok(node);
}
```

- `p.at(x)`, `p.eat(x): Bool`, `p.expect(x): Result<Token, Diag>`, `p.name()`, `p.string()`, `p.number()`,
  `p.mark()`, `p.node(kind, start, children)`, `p.recover(problem, until)` (report, skip, make an error node),
  `p.report(diag)`.
- **The parser records what it is asked.** Each `at`, `eat` and `expect` notes the token tried at the current
  position, each `p.name()` after a `p.ref(kind…)` notes "a name of that kind". When the server runs the translator
  with a cursor, the expected set at the cursor is exactly what a PEG gives (§6): completion of keywords and names
  costs the author nothing.
- `p.define(kind, token, scope:, unique:, export:)`, `p.ref(kind, token)`, `p.enter(scope)` / `p.leave()`: the
  binding table of §3.5, resolved by `std.lang` after the parse with the same two passes and the same diagnostics.
- `p.outline(node, name, symbol)`, `p.fold(node)`, `p.token(token, type)` (semantic-token type of a token):
  §3.7 in code.
- `p.froglet(lang.Expression)` (also `Type`, `Parameters`, `Statements`): hands the input to Froglet's own parser
  and returns a `lang.Hole`, the user's Froglet with its positions, exactly as a `froglet.*` token does in a
  `.fgram`.
- **Diagnostics**: `lang.Diag` carries a code (prefixed with the language id), a message, a span, related
  locations and an optional fix (a text edit); `lang.error(…)`, `lang.warning(…)`.

**Building Froglet: the quote.** A translator never concatenates strings of Froglet. It writes a quote, an
expression whose value is a `lang.Code`, a structured fragment of Froglet whose every piece knows where it comes
from:

```
fun lowerChoice(n: lang.Node, scenes: lang.Token): lang.Code {
    const label = lowerText(n.child(0));
    const target = n.token(1);
    return froglet expr at n {
        __dlg.choice(${label}, ${scenes}.${target})
    };
}
```

- The kinds are `froglet expr { … }`, `froglet stmt { … }`, `froglet decl { … }`, `froglet type { … }`: the
  production the fragment must be.
- **Splices are `${x}`**, as in Froglet's string interpolation; `{ … }` stays a Froglet block or map inside a
  quote. A splice takes a `lang.Code` of a fitting kind, a `lang.Hole` (copied verbatim, positions kept), a
  `lang.Token` (where Froglet wants a name: checked against the identifier rule, refused if it is a keyword), or a
  `String`, `Int`, `Float`, `Bool` (inserted as an escaped literal: text can never become code). A list of `Code`
  splices with `${each xs sep ", "}`.
- **Checked when the translator is compiled**: the quote is parsed with its splices as placeholders of their kind,
  so a translator cannot produce Froglet that does not parse. Types are checked later, when the generated module is
  compiled, and mapped back (§4).
- **Positions**: `at n` anchors the quote's own tokens (glue) to the node `n`; splices bring their own. Turning
  the final `lang.Code` into text produces the source map of §4 as a by-product. The `.fletx` and `.fgram` rules
  hold: glue names start with `__`, holes stay verbatim.
- **How it compiles**: like markup, in the lexer: a quote becomes a call to `std.lang` with the fragment's
  pre-parsed shape as constant data and the splices as arguments. The parser and the backends see an ordinary
  call.

**The entry point** of a translator is one exported function, the contract of §7.3:

```
export fun translate(input: lang.Input): lang.Output
```

`lang.Output` holds the lowered document: the CST, the binding table, the generated module (a list of `froglet
decl` codes), the diagnostics, and for level 3 the other outputs.

`std.lang` is also an ordinary library: a game can parse its own mod scripts or data files at run time with it,
under the game's capabilities like any other code.

### 8.3 Level 2: translators compiled to WASM

- **Build**: `frog build --translator translator/weird.flet` compiles the translator with **no capability at
  all**: an `include` of `std.net`, `std.fs`, `std.process`, the clock or random numbers, or any `extern`, is a
  compile error. The sandbox (§7.3) is the second wall, not the only one.
- **Backend**: Froglet has no WASM backend today (the guide lists it as planned; the playground runs the C#
  compiler on .NET `browser-wasm`, which is not Froglet compiled to WASM). The shortest route is the C backend and
  clang's `--target=wasm32`, freestanding (no WASI, no libc I/O), the C runtime's allocator on linear memory. The
  same backend serves the WASM mods of the modding decision (05/12, session `froglet-caps-mods`): one backend, one
  sandbox, for mods and translators.
- **Development loop**: while writing a language, the translator runs from source on the VM (`frog lang dev`, the
  server watching the source), with the debugger and fast reloads; the package ships the built module (§7.3).
- **In the server**: one call per document version, with fuel; a newer version interrupts the running call
  (fuel set to zero), as `AnalysisScheduler` cancels an analysis today. Results are cached by (module hash,
  document version).

### 8.4 Level 3: other outputs, and `std.lsp`

A translator's output need not be only Froglet:

- **Outputs**: `lang.Output` may carry named outputs, text or bytes (`shaders/water.wgsl`, `app.css`,
  `dialogue.bin`), each with its own source map. frog writes them into the build's output folder at paths the
  project declares, never outside it (no `..`, no absolute path); the translator never writes a file. This is
  what MOSS's `StyleSheet` does today, generalised.
- **A Froglet face for each output**: alongside, the translator emits a typed Froglet module describing what the
  output offers (a shader's bind group layout and entry points as typed functions, a style sheet's styles as
  `Style` values, a bytecode file's entry labels as an enum), so Froglet code that uses the output is checked.
- **Checking the output**: Froglet's type checker does not see WGSL or CSS. The translator checks what it can
  (it is Froglet code, in the sandbox); a host validator may check an output as data at build time (for WGSL, the
  engine's shader validator), its errors mapped back through the output's source map to the source file.
- **Examples it should be able to express**: a shading language that lowers to WGSL for frog-gpu; MOSS itself
  (today a C# provider over LilyFrame's compiler, §10); a game's dialogue or quest bytecode; a binary file format's
  reader generated from a schema.
- **`std.lsp`**: what a translator wants beyond derived features (a custom hover text, inlay hints, a code action
  with its edits) is returned as **data** in `lang.Output` (`lang.Hover`, `lang.Hint`, `lang.Action`), and the one
  language server shows it. A package never runs its own language server: that would be unconfined code with a
  channel to the editor. A `std.lsp` that speaks LSP over stdio, for standalone tools written in Froglet outside
  packages, is possible later, under normal capabilities; it is not part of this design.

### 8.5 How a declaration grows into a translator

A language starts declarative. When it meets a limit (§9), the author does not rewrite it:
`frog lang eject dialogue.fgram` writes the equivalent `std.lang` translator (one function per rule, the
templates as quotes, the `recover` rules as `p.recover` calls), and the corpus (§11) must pass unchanged before and
after. The `.fgram` interpreter and the ejector share the same rule semantics, which keeps level 0 honest: every
declaration is, by construction, a program the author could have written.

### 8.6 Self-hosting the Froglet compiler: not now

Writing Froglet's own compiler in Froglet is a long-term option only. Not now, because:

- the C# compiler is mature: four backends (VM, IL, C, web), the language server and the playground run it
  in-process, and its tests pin a great deal of behaviour that a second compiler would have to reproduce;
- native compile times are slow (the C backend through a C compiler, measured by the compile-times sessions):
  a self-hosted compiler would make every change to the compiler slower to try, and bootstrapping adds a stage;
- the language lacks what a compiler of its size wants (user-defined generics, records, narrowing after `match`);
  self-hosting now would force those features under the pressure of one program.

The milestone that would reopen the question: real translators of size running well on level 2 (`.fletx`'s markup
redeclared on the workbench, §10), and generics delivered.

## 9. Limits, named

### 9.1 Ambiguous grammars

PEG has no ambiguity: ordered choice picks the first alternative that matches. The cost is that the *declared*
grammar may not mean what its author thinks (`A / AB` never matches `AB` as `AB`). The loader warns about the
common shapes it can see (an alternative that is a prefix of a later one; a `*` over something that can match
empty, which is refused), and the corpus is the real check. Languages that are genuinely ambiguous (natural-language
fragments, C's declarations without a symbol table) are out of reach of the declarative form; GLR (tree-sitter) would
reach some of them at a cost in error recovery and predictability that this design does not take.

### 9.2 Indentation-sensitive syntax

The token layer can emit `INDENT` / `DEDENT` / `NEWLINE` from a declared rule (`layout offside` in `tokens`: a
stack of indentation widths, tabs refused or counted as declared), which covers Python- and YAML-like blocks.
What it does not cover: alignment-sensitive layouts (Haskell's `where` aligned with an earlier token), or
indentation whose meaning depends on the parse. The dialogue example avoids the question with `end`.

### 9.3 Incremental parsing cost

- The first version reparses the whole document on each change, with lexing restarted from the first changed line
  (the mode stack at each line start is cached). Packrat memory is O(rules × tokens); with the 2 MB document cap
  and typical grammars that is tens of MB in the worst case, freed after each parse.
- The server already debounces analysis (`AnalysisScheduler`). Lowering and compiling the generated Froglet is the
  same cost as compiling a Froglet file of that size.
- Not in the first version: incremental packrat (reusing memo entries outside the edited region), or a generated
  tree-sitter grammar for editors that want instant structure. Both are possible later without changing
  declarations.

### 9.4 Domain checks beyond types

Types and name binding catch a great deal (a `choice` to a scene that does not exist fails twice: unresolved
reference, then an enum member that does not exist). They do not catch "this scene can never be reached" or "every
scene must end in a choice". The declarative form offers a short, closed list of checks:

```
checks {
    unused  scene  warning "scene `{name}` is never the target of a choice"   except intro
    count   Scene.lines  at most 200
    require Scene  ends with Choice  warning
}
```

(unused definitions, child counts, a node's first or last child kind). Anything beyond that, graph reachability or
arithmetic on literal values, is either a runtime assertion in the language's Froglet runtime (which the templates
call: it runs in the user's program, under its capabilities), or a translator written in Froglet (§8). There is no general constraint
language: the line between "data" and "a program" would be lost.

### 9.5 Other limits

- **Type-directed lowering** (choosing glue by a hole's type) is not available (§3.6).
- **Cross-language binding** stops at exports: a dialogue file can name another dialogue file's exported scenes
  through the generated modules, and Froglet can use them, but a `@ref` cannot resolve to a Froglet declaration
  that is not in a hole.
- **Error messages of glue type errors** are only as good as the template's typed splices: a language author who
  types every splice gets "expected `String`" at the right child; one who does not gets a Froglet message on the
  whole node.
- **Debugging**: stepping through a `.dlg` file in the debugger would need the source map in the debug
  information; the first version steps through the generated Froglet (`frog lower` writes it beside the build).

## 10. Relation to `.fletx` and MOSS

- `.fletx` stays hand-written for now: its lowering is type-directed (`BytecodeCompiler.Ui.cs`) and it lowers
  `state`, `derived`, `effect` and `store` statements, which the embedded form does not model yet. Once the
  workbench exists, redeclaring the markup on it is the best test of the design, and the place to learn which
  constructs are missing.
- MOSS stays a provider: its compiler (LilyFrame's `Moss`) computes CSS, cascade layers and atomic classes, which
  is far beyond a template. It can adopt the source map field of §4 for better positions, and is the natural
  first candidate for level 3 (§8.4) if its compiler is one day written in Froglet rather than C# and Rust.
- `frog new language` gains `--workbench`, writing a manifest with `analyzer: "workbench"`, a starter `.fgram`
  (one token, one rule, one template), a corpus file and its `expect.json`.

## 11. Testing a language (the corpus)

The registry's corpus conventions stay (`corpus/<file>` + `corpus/expect.json`, read by `LanguageCorpusTests`, the
Neovim test and `generate.mjs --check`), with optional sections a workbench language may add per file:

```json
{
  "files": {
    "tavern.dlg": {
      "editorLanguage": "dialogue",
      "language": "dialogue",
      "options": {},
      "diagnostics": [],
      "lowered": "expected/tavern.flet",
      "symbols": ["intro", "pay", "outside"],
      "definitions": [{ "at": "6:21", "target": "10:7" }],
      "completions": [{ "at": "6:21", "includes": ["intro", "outside", "pay"] }],
      "hover": [{ "at": "5:27", "contains": "Int" }],
      "folding": ["3:1-8:3", "10:1-12:3", "14:1-15:3"]
    }
  }
}
```

`lowered` pins the generated Froglet; the others pin one derived feature each, at `line:column` positions. A
language package without a corpus is refused by `frog publish`.

## 12. Comparison

| System | How a language is declared | Editor support | What we take | What we do not |
|---|---|---|---|---|
| **Langium** (TypeScript) | grammar in an Xtext-like DSL; scoping, validation and generation in TypeScript code | LSP derived from the grammar, extended by code | grammar → parser → LSP without writing a server; a grammar DSL close to EBNF | unconfined code in the server (scope providers, validators, generators); our equivalent is a Froglet translator in the sandbox (§8) |
| **Xtext** (Java, EMF) | grammar → EMF metamodel and ANTLR parser; Java/Xtend for scoping, validation, generation | Eclipse, then LSP | the same; the idea of a `@ref` in the grammar (cross-references written as `[Scene]`) | the metamodel layer, Java code, ANTLR's LL(*) ambiguity reports |
| **Spoofax** (SDF3, Statix, Stratego) | declarative syntax (SDF3, SGLR), declarative name binding and types (scope graphs in Statix), rewriting (Stratego) | Eclipse / IntelliJ | **declarative name binding**: our `define`/`ref`/`scope` is a small subset of scope graphs | Statix's general constraint language and Stratego's general rewriting: Turing-complete, so code in all but name |
| **JetBrains MPS** | projectional: structure, editor, constraints, generators as models | its own editor only | the generator idea (models lowered to a host language) | projectional editing: no text files, no diffs, unreadable by other tools and AIs |
| **Racket `#lang`** | a reader and macros, in Racket, run at compile time | DrRacket; syntax colouring via the reader | lowering into the host language with source locations kept; syntax objects as values, which our quote (`froglet expr { … }`, §8.2) mirrors; hygiene-like `__` glue names | arbitrary, unconfined code at compile time: a language package's code runs only in the sandbox |
| **tree-sitter** | grammar in JavaScript, compiled to a C GLR parser; queries for highlights and locals | editors' highlighting, folding, local navigation; incremental | incremental reparse and `locals` queries as a model for scopes; a generated tree-sitter grammar is a possible later target | no lowering or types; the generated parser is native code, which a package could not bring |

In one line: Spoofax's declarative binding, Langium's "grammar gives you an LSP", `.fletx`'s lowering to the host
language's tokens, and a WASM sandbox where the others would run plugin code.

## 13. Questions for the user

Syntax that users will write is shown before it is fixed (DECISIONS, 03/12). Defaults in brackets.

1. The grammar file: a separate `.fgram` file in `project.pad`-like blocks, or a section of `language.json`?
   [`.fgram`]
2. The extension `.fgram`? [yes]
3. Activation inside a Froglet file: `use syntax dialogue;`? [yes]
4. Translators (WASM) off by default, enabled per project by `allow translators`? [yes]
5. The quote: `froglet expr { … }` (also `stmt`, `decl`, `type`), with `${x}` splices rather than `{x}`, since a
   block or a map `{ … }` is valid Froglet inside a quote? [yes]
6. `frog lang eject`, turning a declaration into the equivalent `std.lang` translator? [yes]

## 14. Part 2: the prototype (after the go)

Scope, on branch `feat/lang-workbench`:

1. `Froglet.Workbench` (new project): the `.fgram` reader and checks (§3, §7.1), the lexer with modes and
   `froglet.*` hand-off, the packrat parser with recovery, binding, lowering with source map, `LoweredDocument`.
   No WASM.
2. frog: `WorkbenchSourceModuleProvider` (whole-file form only), `FletSourceModuleResult` source map, `frog lower`.
3. Server: `WorkbenchDocumentAnalyzer`; semantic tokens, diagnostics, document symbols, folding ranges, completion
   (expected set, names, holes), definition, references, rename, hover.
4. `Editors/Languages/dialogue/`: `language.json`, `dialogue.fgram`, `runtime/dialogue.flet`, corpus (a valid
   file, one per error kind: syntax, unresolved scene, duplicate scene, type error in a hole, type error in a typed
   splice) with `expect.json` (§11).
5. Tests: one per derived feature over the corpus, one per declaration refusal (left recursion, backtracking
   pattern, unknown key, runaway output), and an executable example in `Examples/` with its expected output
   (DECISIONS, 04/12).

Not in the prototype: the embedded form, `layout`, `checks`, WASM translators, TextMate generation, and all of §8.
The prototype keeps §8 possible: `LoweredDocument` is the contract, and the parser's expected-set recording, the
binding resolution and the source map are written as a library the future `std.lang` can wrap. Proposed order for
§8 afterwards: `std.lang` on the VM with the quote (level 1), then the WASM backend shared with mods (level 2), then
named outputs (level 3).
