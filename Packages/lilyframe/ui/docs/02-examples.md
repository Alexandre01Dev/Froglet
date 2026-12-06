# Examples

One example per public declaration of `lilyframe.ui`. They call the native library, so frogpkg shows them without a
Run button; `Packages/lilyframe/run-tests.sh` runs each on every Froglet tier and compares what it prints with the
output shown.

## `svgNaturalSize`

```froglet run
import lilyframe.ui.{SvgSize, svgNaturalSize};

List<String> documents = [
    "<svg xmlns='http://www.w3.org/2000/svg' width='40' height='20'/>",
    "<svg xmlns='http://www.w3.org/2000/svg' viewBox='0 0 100 100'/>",
    "<svg xmlns='http://www.w3.org/2000/svg'/>",
    "<html></html>"
];
for (svg in documents) {
    match (svgNaturalSize(svg)) {
        Ok(size) => { print("${size.width} x ${size.height}"); },
        Err(message) => { print(message); }
    }
}
```

```output
40 x 20
150 x 150
the document has neither a size nor a view box
not an SVG document
```

## `renderSvg`

```froglet run
import lilyframe.ui.{renderSvg};

// Not on --native yet: the native backend does not index a list carried by a Result (FLETC1510).
// A red square on the left half of a 20 x 10 document, drawn at its size.
String svg = "<svg xmlns='http://www.w3.org/2000/svg' width='20' height='10'><rect width='10' height='10' fill='#ff0000'/></svg>";
match (renderSvg(svg, 20, 10)) {
    Ok(rgba) => {
        Int left = (5 * 20 + 2) * 4;        // pixel (2, 5)
        Int right = (5 * 20 + 15) * 4;      // pixel (15, 5)
        print(len(rgba));
        print(rgba[left], rgba[left + 1], rgba[left + 2], rgba[left + 3]);
        print(rgba[right + 3]);
    },
    Err(message) => { print(message); }
}
match (renderSvg(svg, 9000, 10)) {
    Ok(rgba) => { print(len(rgba)); },
    Err(message) => { print(message); }
}
```

```output
800
255 0 0 255
0
a picture of 9000 x 10: each side from 1 to 8192 pixels
```

## `maxSvgSide`, `abiVersion`, `svgAbiVersion`

```froglet run
import lilyframe.ui.{maxSvgSide, abiVersion, svgAbiVersion};

print(maxSvgSide());
print(abiVersion() > 0, svgAbiVersion() > 0);
```

```output
8192
true true
```
