# Choose the startup file with a manifest expression

Review the project and its inputs, then run `FROG_PAD_ROOT="$PWD" frog run`
in this directory. The first run prints `development`. Change `MODE=dev` to
`MODE=prod` in `settings.env` and run the same command to print `production`.
Removing `MODE` uses the default. The project never reads the process's `MODE`.
The three file bindings also accept `import`, for example `import "policy.flet" as policy`.

The function in `policy.flet` is also an ordinary Froglet function. To keep the
decision in the manifest, remove the policy include and use:

```text
startup = if (mode == "prod") build.release else build.dev
```

`FROG_PAD_ROOT` grants access to the named project's inputs. Only set it for a
trusted directory, including its links. Paths are checked lexically; the file
host follows symbolic links. Data files are read as whole files before checking
their length. Use small files containing public configuration. The selected
path and the effect of conditions can be visible in diagnostics and outputs.
See [the manifest reference](../../../Docs/MANIFEST.md) for the limits.
