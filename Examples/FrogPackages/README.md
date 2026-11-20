# Package manager sample

Three projects that use each other through a registry:

```text
libraries/texte   a leaf library            (name texte, version 0.1.0)
libraries/json    depends on texte ^0.1.0   (name json, version 1.0.0; module json/format.flet)
meteo             an application            (dependency json ^1.0.0; imports json and json.format)
```

`run-sample.sh` builds `frog`, starts a self-hosted registry (`frog registry serve`, with a publish token) on
port 4873 (`PORT=…` to change it), publishes `texte` then `json`, searches the registry, then installs, lists
and runs `meteo`, which prints:

```text
{ "ville": "Lyon", "ciel": "[ensoleillé]" }
```

Everything happens in a temporary folder with a private `FROG_HOME`, so neither these sources nor `~/.frog` are
touched. `KEEP=1 ./run-sample.sh` leaves the registry running so you can use it from your own projects:

```bash
frog add json --registry http://localhost:4873
```

The same flow works offline without a server: drop `FROG_REGISTRY`, and `frog publish` / `frog add` use the local
folder registry `~/.frog/registry`. See [Docs/PACKAGES.md](../../Docs/PACKAGES.md) for the manifest, lockfile,
commands and registry protocol.
