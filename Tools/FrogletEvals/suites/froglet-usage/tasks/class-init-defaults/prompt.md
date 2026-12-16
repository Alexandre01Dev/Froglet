# Give constructor parameters default values and pass them by name

`init` takes defaults and named arguments like any function: `Window(title: "editor")` skips the others. A named argument is written `name: value`, never `name = value`.

Output:
```text
800 600 app
1024 600 app
800 400 editor
```

Not: `Window(title = "editor")` — refused with `FLET1202: Undefined name 'title'.`; not `width = width` — prints `0 600 app` instead of `800 600 app`

Keywords: default arguments, named arguments, keyword arguments, kwargs, optional parameters, constructor overloads
