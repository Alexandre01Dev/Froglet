# The lock: the same versions everywhere

`frog install` writes `frog.lock`: the exact version of every package, its SHA-256 and who signed it. Commit it: every
later install, on any machine, takes these versions and checks these bytes, until you choose to update. This
walkthrough installs `weather`, publishes a newer `text`, and shows the lock holding until `frog update`.
[README.md](README.md) says how to run these lines yourself.

## Setup: publish text and json

```console
$ cd libraries/text
$ frog publish
Published text 0.1.0
$ cd ../json
$ frog install --allow-new
$ frog publish
Published json 1.0.0
```

## The first install writes the lock

`--frozen` is for continuous integration: it installs exactly what the lock says and refuses to write a lock. Here
there is none yet, so it refuses.

```console
$ cd ../../weather
$ frog install --frozen --allow-new   # exits 1
--frozen requires one
$ frog install --allow-new
Installed
+ json 1.0.0
+ text 0.1.0
$ cat frog.lock
"requires": {
"json": "^1.0.0"
"json": {
"version": "1.0.0",
"integrity": "sha256:
"text": {
"version": "0.1.0",
```

## A new version does not move the lock

`walkthroughs/text-0.1.1` is the same library one patch later. Once it is published, `^0.1.0` allows it, but the lock
still says 0.1.0: `frog install` and `frog install --frozen` change nothing.

```console
$ cd ../walkthroughs/text-0.1.1
$ frog publish
Published text 0.1.1
$ cd ../../weather
$ frog install
Already up to date
$ frog install --frozen
Already up to date
```

## Updating is a decision

`frog update text` moves `text` to the newest version its ranges allow, but a version younger than a day is held back
(see [add.md](add.md)); naming the version takes it now. The lock changes, and the change is what you review and commit.

```console
$ frog update text
2 packages, all up to date
take it now with frog update text@0.1.1
$ frog update text@0.1.1
Updated
~ text 0.1.0 → 0.1.1
$ cat frog.lock
"version": "1.0.0",
"version": "0.1.1",
$ frog run
{ "city": "Lyon", "sky": "[sunny]" }
```
