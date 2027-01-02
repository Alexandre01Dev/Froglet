# MOSS switches for Froglet

Install this library as a direct dependency and run `frog help build` or `frog help embed` in the project.
The command `frog build --target web --moss-tokens live main.flet` lets a page read its CSS variables at runtime.
Use `fixed` for values chosen during compilation. The CLI option overrides `FROGLET_MOSS_TOKENS`.
A normal web build defaults to fixed values. An embedded page defaults to live tokens.

The package ships `frog.options.json` at its root. Each entry declares a long option name, the commands
that offer it, and a compiler feature. The initial supported feature is `moss.tokens` for `build` and `embed`.
The CLI checks installed direct dependencies against `frog.lock` and reads only their declarations.
It never runs the library to list options. A declaration cannot replace a built-in switch.
Conflicting declarations from two packages are rejected.
