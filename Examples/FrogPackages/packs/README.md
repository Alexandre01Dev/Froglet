# A pack: one line that brings several packages

A pack is a package with no code whose `packages { }` names the packages it brings (Docs/PACKAGES.md, "Packs").

```text
libraries/words     demo.words 1.0.0     bracket(word)
libraries/count     demo.count 1.0.0     count(n, one, many)
libraries/letters   demo.letters 1.0.0   line(width), used by demo.banner
libraries/banner    demo.banner 1.0.0    banner(title); depends on demo.letters
toolkit             pack demo.toolkit 1.0.0: demo.words, demo.banner, demo.count
app                 dependencies { demo.toolkit = "^1.0.0" }
```

The app adds the pack and imports its packages by their own names:

```froglet
import demo.words.{bracket};
import demo.banner.{banner};
import demo.count.{count};
```

It does not import `demo.letters`, which only demo.banner may (FLET1734), nor `demo.toolkit`, which has no code
(FLET1748). It prints:

```text
------------
demo.toolkit
------------
[1 pack] [3 packages]
```

`run.sh` builds `frog`, publishes the four libraries and the pack to a folder registry in a temporary folder (a
private `FROG_HOME`; these sources and `~/.frog` stay untouched), then installs, lists and runs the app.
`FrogPackTests.TheExamplePackInstallsAndRuns` does the same without the CLI.

What the pack's manifest may hold, what `frog publish` and the registry check, and how the pack's `capabilities`
line bounds what it brings are in [Docs/PACKAGES.md](../../../Docs/PACKAGES.md) and
[Docs/DESIGN-PACKS.md](../../../Docs/DESIGN-PACKS.md).
