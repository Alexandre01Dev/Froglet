# `.fletx` examples

Each folder is an application with no HTML or CSS file: `frog build --target web <folder> -o <out>` writes the page,
its templates, its style sheet (from MOSS) and its JavaScript. `steps.json` is what a test does to the page (clicks,
host messages, a turn of the clock) and `expected*.txt` what the page then shows; `FletxExampleTests` checks them.

| Folder | Shows |
|---|---|
| `counter` | a component, `state`, `derived`, `effect`, a conditional hole |
| `shared-store` | a `store` shared between files, a list kept by key, a host's messages |
| `form-variants` | `Badge.mobile.fletx` replacing `Badge` on a phone, from one build |
| `styles` | MOSS styles as typed values, variants as arguments (needs `frog` built with MOSS) |

The language is `Docs/froglet/fletx.md`.
