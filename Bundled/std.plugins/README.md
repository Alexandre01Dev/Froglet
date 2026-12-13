# std.plugins

`std.plugins` loads Froglet bytecode at run time as a plugin. The host and the plugin are both compiled with a shared
interface package; the plugin's main object comes back typed by that interface. The plugin runs on a machine of its
own, under its fuel and with only the capabilities its host gives it. Docs/froglet/plugins.md has every rule.

## Use it

```flet
include std.plugins as plugins;
```

## Example

```flet
include std.plugins as plugins;
import game.api.{Mod};

Mod mod = plugins.load<Mod>("build/greeter.fletbc", fuel: 100000);
print(mod.score(21));
plugins.of(mod).reload("build/greeter_v2.fletbc");
```

Examples/Froglet/plugins runs it: `frog build --bytecode greeter.flet -o build/greeter.fletbc`, then
`frog run host.flet`.
