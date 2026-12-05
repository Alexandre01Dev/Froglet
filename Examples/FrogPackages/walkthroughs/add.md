# Adding a dependency

`walkthroughs/report` is an application that imports `json` but does not depend on it yet. This walkthrough adds the
dependency, runs the application, lists what it installed and removes it again. [README.md](README.md) says how to run
these lines yourself.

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

## A new version waits a day

`frog add json` writes `dependencies { json = "^1.0.0" }` into `froglet.fletproj`, then installs it. But `json 1.0.0` was published
seconds ago: frog does not let a range pick a version younger than a day, so that a version published from a hijacked
account can be caught and yanked before it reaches anyone. Nothing is changed when it refuses.

```console
$ cd ../../walkthroughs/report
$ frog add json   # exits 1
Every version of 'json' was published less than 24 hours ago
Name it to take it now: frog add json@1.0.0 (or pass --allow-new).
```

You know this version (you published it), so take it now:

```console
$ frog add json --allow-new
Added json ^1.0.0
+ json 1.0.0
+ text 0.1.0
$ cat froglet.fletproj
    dependencies { json = "^1.0.0" }
$ frog run
{ "city": "Lyon", "wind": "12 km/h" }
```

`text` came along: `json` depends on it. The application can import `json` only; importing `text` would need its own
`frog add text`.

```console
$ frog list
report 0.1.0
└── json 1.0.0
└── text 0.1.0
1 direct dependency, 1 indirect
```

## Remove it

`frog remove` takes the entry out of the manifest and uninstalls what nothing needs any more.

```console
$ frog remove json
Removed json
- json 1.0.0
- text 0.1.0
```
