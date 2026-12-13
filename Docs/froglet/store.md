# std.store: state that survives a reload

A program that swaps its code while it runs (a plugin reloaded by its host, today) keeps the state it declared as
**store fields**. Everything else starts over from the new code. std.store does only the basic, safe moves itself; a
host decides, plugin by plugin, what happens to the rest, and a migration hook lets any library go further.

## Quick start

`Examples/Froglet/store` is a game whose player plugin is reloaded twice, from a folder that holds it:

```bash
cd Examples/Froglet/store
frog build --bytecode player_v1.flet -o build/player_v1.fletbc
frog build --bytecode player_v2.flet -o build/player_v2.fletbc
frog build --bytecode player_v3.flet -o build/player_v3.fletbc
frog run host.flet
```

It prints:

```text
Ada has 15 coins
Ada has 30 coins
reload 2:
  converted coins (Int -> Float)
  kept name
  added level
  dropped bonus (Int)
Ada has 45 coins at level 1
reload 3 refused: FLET3116
Ada has 60 coins at level 1
reload 3:
  kept coins
  kept name
  migrated level
Ada has 80 coins, rank level 1
```

## Declaring store fields

At the top of a module, `store` before `var` makes the variable a store field. It is written with its type and its
first value:

```froglet
store var coins: Int = 0;
store var name: String = "Ada";
export store var level: Int = 1;   // exported like any variable
```

Inside the module a store field is an ordinary variable. `store` stays an ordinary name everywhere else
(`var store = 3` compiles). A store field without its type or its value is refused (`FLET1945`).

The compiler follows each field with a hidden global, `__store__name`, holding the type as written. The bytecode
therefore carries the schema whatever backend built it, debug section stripped or not.

## What a reload does

For each field of the new code, in order:

| Old version | New version | Result | Report line |
|---|---|---|---|
| same name, same type | | the old value | `kept coins` |
| `Int`, or `T` | `Float`, or `T?` | the old value, converted | `converted coins (Int -> Float)` |
| absent | | its initialiser | `added level` |
| another type | | **conflict**: reset to its initialiser, or the reload is refused | `reset hp (String -> Int)` |
| an object of a class | | **conflict**, as a type change: objects do not cross versions | `reset pet (Pet: …)` |

and for each field the new code no longer declares: **conflict**, dropped or refused (`dropped bonus (Int)`).

Values carried are data: numbers, Bools, Strings, null, lists, maps, records (rebuilt with the new code's record of
the same name and fields), enums (by their variant's name), and any nesting of these. They are deep-copied into the
new version. `p.report()` gives the lines of the last reload.

A module with no store field in either version keeps the older rule of std.plugins: each global whose name and
scalar kind (Bool, Int, Float, String) did not change keeps its value.

## The policy, per plugin

The host chooses at load what a conflict does:

```froglet
include std.plugins as plugins;
include std.store as store;

Player hero = plugins.load<Player>("build/player.fletbc",
    removed: store.OnRemoved.refuse,     // default: store.OnRemoved.drop
    retyped: store.OnRetyped.refuse);    // default: store.OnRetyped.reset
```

A refusal is transactional: the reload fails with `FLET3116`, the message lists every field at fault, and the old
version keeps running with its state untouched. Widening (`Int` to `Float`, `T` to `T?`) never counts as a conflict.

## Migrations: the low-level hook

std.store has no migration language of its own. A host (or a library a host uses) registers a hook that runs during
each reload, after the new code started and before the policy decides:

```froglet
p.onReload(fun(change: store.Change): Void {
    // change.old: the old fields (name, type, value); change.incoming: the new ones; change.conflicts: as text.
    if (change.typeOf("level") == "Int") {
        change.set("level", "level ${change.value("level")}");   // write the new field: no longer a conflict
    }
    if (change.had("gems")) {
        change.accept("gems");                                     // let the removal through even under `refuse`
    }
});
```

| Call | What it does |
|---|---|
| `change.old`, `change.incoming` | `List<store.Field>`: `name`, `type` (as written), `value` |
| `change.conflicts` | `List<String>`: `removed gems (Int)`, `retyped level (Int -> String)` |
| `change.had(name)`, `change.value(name)`, `change.typeOf(name)` | The old field |
| `change.set(name, value)` | Writes the new version's field (`migrated level` in the report) |
| `change.accept(name)` | The policy's default (drop or reset) goes through for this field |

A field a hook sets is no longer a conflict; a conflict nobody accepted is decided by the policy. An error thrown in a
hook fails the reload the same way: the old version keeps running.

## Error codes

| Code | Meaning |
|---|---|
| `FLET1945` | `store var` without its type or its first value |
| `FLET3116` | The reload was refused by the store policy, or a hook wrote a field the new code does not have, or a value that is not data |

## Not done yet

- Hot reload of a web app (`store { … }` in `.fletx`, Docs/froglet/web.md) and `Embed.flet`'s `keepState` keep their
  own rules for now; both are meant to move onto these rules.
- The new code's top level runs before the policy decides, so its side effects (a `print`) happen even when the
  reload is then refused.
- Objects of classes do not cross versions; a hook can rebuild one from data.
