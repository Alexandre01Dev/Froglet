# Plugins: Froglet code loaded at run time (std.plugins)

A Froglet program can load other Froglet code while it runs, call it through typed interfaces, replace it with a new
version without stopping, and let it go. The loaded code is a **plugin**: it runs on a machine of its own, under a fuel
limit, and reaches only what its host hands it. The model is the one Bukkit, VS Code or Eclipse use (a shared contract,
a main class), with a sandbox none of them has.

- [Quick start](#quick-start)
- [The shared contract](#the-shared-contract)
- [The API](#the-api)
- [Fuel](#fuel)
- [Capabilities](#capabilities)
- [Reload](#reload)
- [Values that cross](#values-that-cross)
- [Errors](#errors)
- [Where it runs, and what is not done yet](#where-it-runs-and-what-is-not-done-yet)

## Quick start

`Examples/Froglet/plugins` is a game and three plugins:

```bash
cd Examples/Froglet/plugins
frog build --bytecode greeter.flet -o build/greeter.fletbc
frog build --bytecode greeter_v2.flet -o build/greeter_v2.fletbc
frog build --bytecode spinner.flet -o build/spinner.fletbc
frog run host.flet
```

```text
[plugin] hello, Ada!
score: 43
score: 44
version: greeter 1
old object alive: false
[plugin] welcome back, Ada!
score: 213
version: greeter 2 generation: 1
spinner stopped: FLET5001
greeter unloaded
after unload: FLET3113
```

## The shared contract

Host and plugin import the same file, so both are compiled with the same interfaces:

```flet
// game/api.flet
export interface HostApi { fun log(text: String); fun playerName(): String; }
export interface Mod { fun onEnable(api: HostApi); fun score(points: Int): Int; }
```

The plugin implements `Mod` in an exported class, its **main class**:

```flet
// greeter.flet
import game.api.{HostApi, Mod};

export class Greeter : Mod {
    fun onEnable(api: HostApi) { api.log("hello, " + api.playerName() + "!"); }
    fun score(points: Int): Int { return points * 2; }
}
```

The host loads it and calls it as any `Mod`:

```flet
include std.plugins as plugins;
import game.api.{HostApi, Mod};

Mod mod = plugins.load<Mod>("build/greeter.fletbc", fuel: 100000);
mod.onEnable(Console());        // Console is the host's class implementing HostApi
print(mod.score(21));
```

At load, every interface both sides declare is compared, method by method (name, number of parameters, return type).
A plugin built against an older version of the contract is refused (`FLET3111`) before any of its code runs, with the
methods that differ. Version a contract by changing it: a plugin that does not match is a plugin to rebuild.

The main class is the class `main:` names, or else the plugin's one exported class that implements an interface its
host also declares. Several candidates, or none, is `FLET3115`.

## The API

```flet
include std.plugins as plugins;
```

| Call | What it does |
|---|---|
| `plugins.load<T>(path, engine:, fuel:, caps:, main:)` | Loads the plugin and answers its main object, typed `T` |
| `plugins.open(path, …)` | Loads the plugin and answers its `Plugin` |
| `plugins.of(instance)` | The `Plugin` an object of a plugin comes from |
| `plugins.alive(instance)` | Whether the object belongs to its plugin's current, loaded version |
| `p.main()` | The main object (made once per version) |
| `p.create("Enemy", [10])` | A new object of the plugin's exported class `Enemy` |
| `p.call("version")`, `p.call("total", [items])` | Calls a top-level function by name and answers its result as `Any?`: the dynamic way, for what no interface names |
| `p.reload(path)` | Replaces the code ([Reload](#reload)); an empty path reloads the same file |
| `p.unload()` | Runs the `onUnload` actions, then lets the plugin go |
| `p.onUnload(fun() { … })` | Where the host drops what the plugin registered through its `HostApi` |
| `p.loaded()`, `p.generation()`, `p.fuelSpent()` | Its state |

`engine:` is `plugins.Engine.auto` (the default) or `plugins.Engine.vm`; `jit` and `native` are refused for now
([below](#where-it-runs-and-what-is-not-done-yet)).

## Fuel

Fuel is an instruction budget. `fuel: 100000` gives each call into the plugin (a method, a constructor, its top level
at load) 100,000 instructions; past it the call fails with `FLET5001`, the host catches it like any error, and the
plugin is still loaded and usable. A loop that never ends cannot freeze the host. `fuel: -1`, the default, is no limit.
A call back from the plugin into the host does not spend the plugin's fuel; a call from there into the plugin again
spends what is left of the outer call's.

```flet
Mod spinner = plugins.load<Mod>("build/spinner.fletbc", fuel: 10000);
try { spinner.score(1); } catch (error: Error) { print(error.code); }   // FLET5001
```

## Capabilities

A plugin has no ambient authority. It uses the same capabilities as a program (FROGLET_SPEC.md §15.4.8,
`FletRuntimeGrants`): what is not in its `caps` it does not get, and it never gets more than its host holds.

| `caps` entry | Gives the plugin |
|---|---|
| `"net"`, `"net:api.example.com:443"` | every endpoint the host may reach, or this one |
| `"fs:saves"`, `"fs-read:assets"` | a folder to read and write, or to read, relative to the host's manifest |
| `"env"`, `"env:HOME"`, `"env:FROG_*"` | variables |
| `"process"` | `std.process`, only from a host that is not itself under its project's grants |
| `"plugin"` | `std.plugins`: loading plugins of its own, read under the grants it was given |

`std.plugins` stands for the `fs` capability (it reads plugin files): a library package that loads plugins declares
`capabilities fs`, like one that reads files.

A plugin whose code calls a module that stands for a capability it was not given is refused at load (`FLET3112`); so
is a cap its host does not hold. `extern` is never given: the verifier refuses any `CallExtern`. The plugin's file is
read under the host's own grants: the example's `project.pad` says `capability fs-read "build"`.

## Reload

`p.reload(path)` is transactional. The new file is read, verified, checked against the host's interfaces and its top
level run, all under its fuel, before anything of the old version changes. If any step fails, the old version keeps
running and `reload` throws the failure.

Once swapped:

- a plugin that declares `store var` fields keeps them by std.store's rules, under the policy the host gave at load
  (`removed:`, `retyped:`) and the hooks it registered with `p.onReload` ([store.md](store.md)); `p.report()` says
  what each field became;
- a plugin without store fields keeps its globals whose name the old code had, holding a Bool, an Int, a Float or a
  String of the same kind in both; any other global starts from its initialiser;
- every object of the old version is stale: a call on it fails with `FLET3113`, and `plugins.alive(obj)` is false.
  Ask the plugin for new ones (`p.main()`).

## Values that cross

| Value | Crosses as |
|---|---|
| `null`, Bool, Int, Float, String, Error | itself |
| a List | a copy, each item crossing by these rules |
| an object | a proxy: the same object, its methods running where it lives; `is` and interface types work on it |
| an object that comes back | the original object |
| anything else (maps, records, enums, functions) | refused (`FLET3114`) for now |

A proxy has no fields: only methods cross, which is what an interface offers.

## Errors

Every failure is a Froglet error the host can catch, with its code:

| Code | When |
|---|---|
| `FLET3110` | the file cannot be read, is not bytecode, or fails the verifier |
| `FLET3111` | a shared interface differs between host and plugin |
| `FLET3112` | a capability the plugin needs and was not given, or that its host does not hold |
| `FLET3113` | a call on an object of an unloaded plugin, or of a version a reload replaced |
| `FLET3114` | a value that cannot cross |
| `FLET3115` | no main class, several, a class or a constructor that does not exist, an engine not available |
| `FLET5001` | the call ran out of fuel |
| `FLET3006` | the host may not read the plugin's file |

An error the plugin throws reaches the host with its own code and the plugin's message.

## Where it runs, and what is not done yet

- The host runs on the virtual machine (`frog run`, the default tier). On `--il` and `--native`, `plugins.open` fails
  with `FLET3115` saying so.
- `engine: jit` and `engine: native` (FletVm's JIT and native tier, embedded through `Tools/FletVm/Embed.flet`) are the
  next step. Embed.flet's C ABI has no callbacks yet, which a plugin calling its `HostApi` needs.
- State kept across a reload is the scalar-global rule above. `std.store` (fields kept by name and type, a report of what
  was kept, a reload policy per plugin) is the next step.
- Maps, records and enums do not cross yet.

Implementation: `Froglet/StandardLibrary/Plugins` (the module and `FletPluginRuntime`), `Froglet/Runtime/FletForeignObject.cs`
and `FletVirtualMachine.Plugins.cs` (calls between machines), `FletHost.CreatePluginHost`, and the verifier's granted
capabilities (`FletBytecodeVerifier.Verify`). Tests: `Tests/Froglet.Tests/PluginTests.cs`.
