# Examples

One example per public declaration of `lilyframe.compiler`. They call the native library, so frogpkg shows them
without a Run button; `Packages/lilyframe/run-tests.sh` runs every `froglet run` block on each Froglet tier and
compares what it prints with the output shown. An example cannot make a site folder of its own, so the ones that
compile a real page are shown without running; the package's tests compile one (`testdata/site`).

## `compileSite`

```froglet
import lilyframe.compiler.{Page, Section, compileSite};

match (compileSite("/srv/pond-site", "index.html", 1280.0, 800.0)) {
    Ok(compiled) => {
        using var page = compiled {
            if (page.compiled()) {
                print("${page.byteCount(Section.Nodes)} bytes of node records");
            } else {
                print("refused: ${page.byteCount(Section.Unsupported)} bytes of reasons");
            }
        }
    },
    Err(message) => { print(message); }
}
```

What it refuses before reading anything:

```froglet run
import lilyframe.compiler.{Page, compileSite};

match (compileSite("pond-site", null, 1280.0, 800.0)) {
    Ok(compiled) => { compiled.dispose(); },
    Err(message) => { print(message); }
}
match (compileSite("/srv/pond-site", null, 0.0, 800.0)) {
    Ok(compiled) => { compiled.dispose(); },
    Err(message) => { print(message); }
}
match (compileSite("/no/such/site", "about.html", 1280.0, 800.0)) {
    Ok(compiled) => { compiled.dispose(); },
    Err(message) => { print(message); }
}
```

```output
the site's folder must be an absolute path: pond-site
a window of 0 x 800: both sides must be more than 0
the page could not be read: about.html in /no/such/site
```

## `isAbsolute`

```froglet run
import lilyframe.compiler.{isAbsolute};

print(isAbsolute("/srv/site"), isAbsolute("C:\\site"), isAbsolute("d:/site"), isAbsolute("\\\\server\\share"));
print(isAbsolute("site"), isAbsolute("C:site"), isAbsolute("\\site"));
```

```output
true true true true
false false false
```

## `Section`

```froglet run
import lilyframe.compiler.{Section};

print(Section.Nodes, Section.Unsupported, Section.Media);
```

```output
Nodes Unsupported Media
```

## `abiVersion`

```froglet run
import lilyframe.compiler.{abiVersion};

print(abiVersion());
```

```output
2
```
