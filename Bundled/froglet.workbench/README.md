# froglet.workbench

The language workbench lets a project declare a small language of its own (dialogues, quests, level data) as data:
a `language.json` manifest and a `.fgram` grammar. From those two files alone, frog compiles each file of the
language into a typed Froglet module, and the Froglet language server gives the language colours, diagnostics,
outline, folding, completion, go to definition, references, rename and hover.

## Use it

There is nothing to include: `froglet.workbench` is a syntax package, not a module. A project uses it by giving a
language a folder and then including files of that language by path.

1. Put the language in `.froglet/languages/<id>/` in the project: its `language.json` and its `.fgram` file.
   Languages are also found in an installed package's `languages/<id>/` folder, in the folders listed in
   `FROGLET_LANGUAGES`, and in the `languages/` folder beside frog.
2. Include a file of the language from Froglet. frog recognises it by its extension (`match.extensions` in the
   manifest) and compiles the lowered module in its place.

```json
{
  "schemaVersion": 1,
  "id": "dialogue",
  "kind": "language",
  "displayName": "Dialogue",
  "match": { "extensions": [".dlg"] },
  "comments": { "line": "#" },
  "analyzer": "workbench",
  "workbench": { "grammar": "dialogue.fgram" }
}
```

## Example

The `dialogue` language ships beside frog. A file of it, `tavern.dlg`:

```text
dialogue tavern(name: String, gold: Int)

scene intro
    Barkeep: "Welcome, {name}. You have {gold} gold."
    choice "Order a drink" -> bar if {gold >= 5}
    choice "Step outside" -> outside
end

scene bar
    Barkeep: "That will be 5 gold. \"Cheers!\""
    choice "Back to the door" -> outside
end

scene outside
    Narrator: "The night is cold; {name} walks home."
end
```

Used from Froglet, where its lowering exports the class `Tavern` and the enum `TavernScene`:

```flet
include "tavern.dlg" as tavern;

var rich = tavern.Tavern("Ada", 7);
print("lines said", rich.run(TavernScene.intro, [0, 0]));
```

Errors in `tavern.dlg`, the language's own and Froglet's inside its holes, are reported at their place in that file.
`frog lower tavern.dlg` prints the Froglet module it becomes; `frog lower tavern.dlg --map` prints the source map.

## The `.fgram` file

| Block | Holds |
|---|---|
| `language <id> { … }` | the start rule, and optionally a version, the Froglet version targeted and a runtime `.flet` file |
| `tokens { … }`, `mode <name> { … }` | the lexer: `skip`, `token` and `keywords` lines, patterns as literals or regular expressions, `as <type>` for colouring, `push` and `pop` between modes, and `push froglet.<entry> until "<c>"` to hand a hole to Froglet's own lexer |
| `rules { … }` | the grammar as parsing expressions (sequence, ordered choice, `*`, `+`, `?`, lookahead, labels), with `recover Rule until TOKEN` so one bad line does not hide the rest |
| `lower { … }` | a template per rule or token, with splices such as `{label}`, `{label: Type}`, `{each path sep "…" or "…"}`, `{escape(x)}`, `{file.name}` and `{runtime}` |

Annotations after a rule give the editor features: `@scope`, `@define`, `@ref` and `@node(outline: …, symbol: …,
fold)`. Nothing in a manifest or a `.fgram` file is executed, and every limit (file sizes, nesting, the lowering's
output and work) is bounded.

## Capabilities

The package declares none. The lowered module and the language's runtime are the language's code, not the project's:

- they may include only files inside the language's folder (FLET1738 otherwise);
- a language shipped by an installed package gets that package's capabilities, and no more;
- any other language (in `.froglet/languages`, in `FROGLET_LANGUAGES`, beside frog) gets none: a module that needs
  one, such as `std.fs` or `std.process`, is refused (FLET1736) even when the project itself may use it.

## Status

A prototype. Implemented: whole-file languages included by path, `frog lower`, and the language server's features.
Not implemented: a language embedded inside a `.flet` file, `use syntax`, the `layout` and `checks` blocks,
translators written in Froglet, and `std.lang`.

Docs/LANG-WORKBENCH.md in the Froglet repository is the reference for what the current code accepts;
Docs/DESIGN-LANG-WORKBENCH.md is the design, with what is planned. The complete example is
Editors/Languages/dialogue (the language) and Examples/Froglet/dialogue (the program).
