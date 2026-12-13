# std.store

`store var name: Type = value` marks the state a reload carries to the next version of the code. `std.store` holds
what a host chooses about it (`OnRemoved`, `OnRetyped`) and what a migration hook receives (`Change`, `Field`).
Docs/froglet/store.md has every rule.

## Use it

```flet
include std.store as store;
```

## Example

```flet
include std.plugins as plugins;
include std.store as store;
import game.api.{Player};

Player hero = plugins.load<Player>("build/player_v1.fletbc", retyped: store.OnRetyped.refuse);
plugins.of(hero).onReload(fun(change: store.Change): Void {
    if (change.typeOf("level") == "Int") {
        change.set("level", "level ${change.value("level")}");
    }
});
```

Examples/Froglet/store runs it: see the commands at the top of its host.flet.
