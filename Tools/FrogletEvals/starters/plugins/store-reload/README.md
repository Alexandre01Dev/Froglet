# A plugin whose state survives a reload (std.store)

`store var` fields of the plugin are carried to the next version on `p.reload(...)`: `coins` Int -> Float is
converted, `name` kept, `bonus` dropped, `level` added with its default. `p.report()` lists what happened.

Run: frog build --bytecode player_v1.flet -o build/player_v1.fletbc > /dev/null && frog build --bytecode player_v2.flet -o build/player_v2.fletbc > /dev/null && frog run host.flet

Change first: a `store var` in `player_v2.flet`, then read the reload report.
A change that loses data (Int -> String) is refused under `retyped: store.OnRetyped.refuse`; `p.onReload` can migrate it.
