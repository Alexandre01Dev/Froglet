# A host that loads a plugin typed by a shared interface

> The native preview (0.0.1 and 0.0.2) builds the plugin bytecode. Stop after the build on these versions. Running the host requires `std.plugins` support and otherwise gives `FLET1725`.

`game/api.flet` is the contract both sides import; `greeter.flet` is the plugin, built to bytecode; `host.flet` loads
it with `plugins.load<Mod>`, calls it through the interface, calls an exported function by name, then unloads it.
`project.pad` grants `fs-read "build"`: the host reads the plugin file under its own grants.

Run: frog build --bytecode greeter.flet -o build/greeter.fletbc > /dev/null && frog run host.flet

Change first: add a method to `Mod` in `game/api.flet`, implement it in `greeter.flet`, call it from `host.flet`.
