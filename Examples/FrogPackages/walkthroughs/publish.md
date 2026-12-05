# Publishing a package

`text` is a leaf library; `json` depends on it. This walkthrough checks a package before sending it, signs and
publishes both, shows that a published version never changes, and finds them with `frog search`. The registry is
frogpkg; [README.md](README.md) says how to run these lines yourself.

## Check before sending

`--dry-run` compiles the package, packs it as `frog publish` would, runs its runnable examples and lists the files the
archive holds, without sending anything. The `docs/` files are the documentation package `frog doc` builds from the
`///` comments: the registry shows it as the package's API pages.

```console
$ cd libraries/text
$ frog publish --dry-run
Ready to publish text 0.1.0 (dry run)
README.md
docs/api.json
froglet.fletproj
text.flet
```

## Sign, then publish

A signing key stays on your machine (in `FROG_HOME`); its public half is registered with the registry. From then on
the registry refuses an unsigned publish from your account, so a stolen token alone cannot publish in your name.

```console
$ frog key generate
Created a signing key
Once registered, the registry refuses your unsigned publishes.
$ frog key register --label walkthrough
Registered the signing key
$ frog publish
Published text 0.1.0
signed by ed25519:
To use it: frog add text
```

## A published version never changes

Publishing the same version again is refused: whoever installed `text 0.1.0` keeps exactly the bytes their
`frog.lock` names. A fix is a new version (see [lock.md](lock.md)); a bad version is yanked (see [yank.md](yank.md)).

```console
$ frog publish   # exits 1
text 0.1.0 is already published: a published version never changes.
```

## A package with a dependency

`json` declares `dependencies { text = "^0.1.0" }`. It installs its dependency before it is published, so that `frog publish`
can compile it and run the runnable examples of its README and `docs/` against the real `text`. The registry was empty
a minute ago, so every version is younger than a day: `--allow-new` takes it anyway (see [add.md](add.md)). An unsigned publish
is refused now that the account has a key: `--no-sign` shows it.

```console
$ cd ../json
$ frog install --allow-new
+ text 0.1.0
$ frog publish --no-sign   # exits 1
Publishing refused
'alice' signs their packages: this publish carries no signature.
$ frog publish
Published json 1.0.0
signed by ed25519:
3 runnable examples checked
```

## Find it

```console
$ frog search json
Write simple JSON objects from Froglet
```
