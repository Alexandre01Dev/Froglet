# Yanking a version

A version with a bug or a leaked secret cannot be deleted: projects already depend on its exact bytes. It is yanked
instead. A range no longer picks it, so no new project starts using it, while a project whose `frog.lock` holds it
keeps installing it until its authors update. [README.md](README.md) says how to run these lines yourself.

## Setup: publish text and json, install weather

```console
$ cd libraries/text
$ frog publish
Published text 0.1.0
$ cd ../json
$ frog install --allow-new
$ frog publish
Published json 1.0.0
$ cd ../../weather
$ frog install --allow-new
+ json 1.0.0
$ frog run
{ "city": "Lyon", "sky": "[sunny]" }
```

## Yank json 1.0.0

Only an owner of the package can yank, with a token that allows it.

```console
$ frog yank json@1.0.0
Yanked json 1.0.0
Projects whose frog.lock holds it still install it
```

## A locked project still installs it

`weather`'s lock names `json 1.0.0`: even from nothing (`.frog` removed), it installs and runs as before.

```console
$ rm -r .frog
$ frog install
Already up to date
$ frog run
{ "city": "Lyon", "sky": "[sunny]" }
```

## A new dependency does not pick it

`report` has no lock. `^1.0.0` would pick 1.0.0, but it is yanked:

```console
$ cd ../walkthroughs/report
$ frog add json --allow-new   # exits 1
Every published version is yanked.
Yanked (a range never picks them; a frog.lock that holds one still installs it): 1.0.0
```

## Undo

A yank can be undone, for a version yanked by mistake:

```console
$ frog yank json@1.0.0 --undo
Restored json 1.0.0
$ frog add json --allow-new
Added json ^1.0.0
+ json 1.0.0
```
