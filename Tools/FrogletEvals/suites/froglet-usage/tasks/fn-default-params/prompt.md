# Give a parameter a default value

`title: String? = null` makes the argument optional. A default must be a constant (a literal, `null`, or a list or map of literals), and parameters with defaults come after the required ones.

Output:
```text
Kat Dr. Mo
```

Not: `fun label(title: String? = null, name: String)` — refused with `FLET1296: Required parameter 'name' cannot follow a parameter with a default value.`; not `title: String? = defaultTitle()` — refused with `FLET1295: The default value of parameter 'title' must be a constant expression (a literal, null, or a list or map of literals).`; not no null check before `"${title} ${name}"` — prints `null Kat Dr. Mo` instead of `Kat Dr. Mo`

Keywords: default parameter, optional argument, default value, overload, None default, optional parameter
