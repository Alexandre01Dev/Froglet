# interface/todo-form

A list fed by a form: a text field and a button add a row, a checkbox marks it done (`variant done` in `app.moss`).
The logic is plain Froglet in `todos.flet`; the screen is `app.fletx`. The build needs a `frog` with MOSS.

Run: mkdir -p site && cp *.flet *.fletx *.moss site/ && frog build --target web site -o web > /dev/null && ls web

To see it after typing: `capture_screen.sh . <out dir> actions.json`, with
`[{"input": "#text", "text": "Buy milk"}, {"click": "#add"}]`.
Change first: add a field to `Todo` in `todos.flet`, then show it in `Item`.
