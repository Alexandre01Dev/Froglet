# Plugins under limits: fuel and capabilities

> The native preview (0.0.1 and 0.0.2) builds the plugin bytecode. Stop after the build on these versions. Running the host requires `std.plugins` support and otherwise gives `FLET1725`.

`spinner.flet` loops forever: `fuel: 10000` stops each call with FLET5001 and the plugin stays loaded.
`reader.flet` calls `std.fs`: loaded without `caps` it is refused (FLET3112); with `caps: ["fs-read:build"]` it runs.
A plugin never gets more than its host holds: the host's `project.pad` grants `fs-read "build"`.

Run: frog build --bytecode spinner.flet -o build/spinner.fletbc > /dev/null && frog build --bytecode reader.flet -o build/reader.fletbc > /dev/null && frog run host.flet

Change first: the `fuel:` and `caps:` arguments of `plugins.load` in `host.flet`.
