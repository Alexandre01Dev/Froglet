# interface/themed-forms

A page with a light and a dark theme (`tokens`, then `tokens @dark` in `app.moss`) and two forms of device:
`Badge.mobile.fletx` replaces `Badge` on a phone, and the `@mobile` blocks change sizes there. The build needs a
`frog` with MOSS.

Run: mkdir -p site && cp *.fletx *.moss site/ && frog build --target web site -o web > /dev/null && ls web

To see the four cases: `capture_screen.sh . <out dir>` writes mobile and desktop, light and dark.
Change first: a colour in both `tokens` blocks, or a size in a `@mobile` block.
