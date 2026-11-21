# Package manager sample

Three projects that use each other through a registry:

```text
libraries/text    a leaf library           (name text, version 0.1.0)
libraries/json    depends on text ^0.1.0   (name json, version 1.0.0; module json/format.flet)
weather           an application           (dependency json ^1.0.0; imports json and json.format)
```

`run-sample.sh` builds `frog`, starts a self-hosted registry (`frog registry serve`, with a publish token) on
port 4873 (`PORT=…` to change it), publishes `text` then `json`, searches the registry, then installs, lists
and runs `weather`, which prints:

```text
{ "city": "Lyon", "sky": "[sunny]" }
```

Everything happens in a temporary folder with a private `FROG_HOME`, so neither these sources nor `~/.frog` are
touched. `KEEP=1 ./run-sample.sh` leaves the registry running so you can use it from your own projects:

```bash
frog add json --registry http://localhost:4873 --allow-new
```

`--allow-new` is there because these versions were just published: from an HTTP registry, frog waits a day before
a range picks a new version, unless the version is named (`frog add json@1.0.0`). See "Supply-chain defences" in
the package guide.

The same flow works offline without a server: drop `FROG_REGISTRY`, and `frog publish` / `frog add` use the local
folder registry `~/.frog/registry`. See [Docs/PACKAGES.md](../../Docs/PACKAGES.md) for the manifest, lockfile,
commands and registry protocol.
