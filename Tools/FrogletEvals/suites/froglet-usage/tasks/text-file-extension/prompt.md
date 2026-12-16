# Get a file's extension (the text after the last dot)

Walk back from the end with a descending range, `name.length - 1..-1 step -1`; the first dot found from the left gives `tar.gz` for `archive.tar.gz`.

Output:
```text
gz []
```

Not: `name.substring(name.indexOf(".") + 1)` — prints `tar.gz []` where the example prints `gz []`.

Keywords: file extension, suffix, last dot, path, extname, splitext, lastIndexOf, filename
