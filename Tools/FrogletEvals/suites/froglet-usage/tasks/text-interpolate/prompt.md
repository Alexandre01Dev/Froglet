# Insert variables into a string (string interpolation)

Write `${name}`, always with braces. A `$` that is not followed by `{` is ordinary text, so the Kotlin, Groovy and shell shorthand `$name` prints itself.

Output:
```text
Ada is 36 years old
```

Not: `"$name is $age years old"` — prints `$name is $age years old` where the example prints `Ada is 36 years old`.

Keywords: interpolation, template string, f-string, format, ${}, string template, placeholder
