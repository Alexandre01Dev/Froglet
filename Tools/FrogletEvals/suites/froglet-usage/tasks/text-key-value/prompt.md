# Split "key=value" text at the first separator

Cut at the first `=`: the key is before it, the value starts one past it, so a value may contain `=` too.

Output:
```text
volume 80=max
```

Not: `setting.substring(at)` — prints `volume =80=max` where the example prints `volume 80=max`.

Keywords: key value, parse setting, partition, split once, substringBefore, substringAfter, ini, config line
