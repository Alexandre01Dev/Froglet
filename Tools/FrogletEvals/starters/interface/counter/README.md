# interface/counter

A screen with one `state`, a `derived` value, a click and a conditional hole, styled with typed MOSS (`app.moss`).
The build needs a `frog` with MOSS (a release); a `frog` without it gives FLET1280.

Run: mkdir -p site && cp *.fletx *.moss site/ && frog build --target web site -o web > /dev/null && ls web

The page is `web/app.html`. To see it: `bash Tools/FrogletEvals/scripts/capture_screen.sh . <out dir>`.
Change first: add a style or a variant in `app.moss`, and use it in `app.fletx` as `s.name(variant: value)`.
