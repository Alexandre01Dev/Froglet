Write the page `app.html` of a small web page, with its script inline: a form of two fields, with an error line until both are filled.

What the page shows, inside one form block:
- a text field with the id `name` (an `input` element);
- a text field with the id `email` (an `input` element);
- under them, one line of message:
  - while either field is empty or holds only spaces: a paragraph with the id `error` and the text `Fill in both fields.`;
  - once both fields hold some text: instead, a paragraph with the id `ready` and the text `Ready to send.` (the `error` paragraph is then gone).

What it does, as the person types (at each key, not only when they leave a field):
- When the page opens, both fields are empty: the `error` line shows.
- With only the name filled, the `error` line still shows.
- With both filled, the `ready` line shows instead.
- If a field is emptied again, the `error` line comes back.

The look: the file `app.css` below sits beside the page. Link it and use its classes; do not change it and do not write any other style. In it, a choice of a style is an attribute `data-<variant>="<option>"`. The form block uses the class `form`; both fields use `field`; the message line uses `message`, with its `data-tone` set to `error` for the `error` line and to `ok` for the `ready` line.

`app.css`:

```css
/* The look of the contact form: the plain CSS twin of froglet-screens' app.moss for this screen. */
:root {
    --ink: #1b2130;
    --danger: #b91c1c;
    --good: #15803d;
    --line: #d4d4d8;
}

.form {
    display: flex;
    flex-direction: column;
    gap: 8px;
    padding: 16px;
    color: var(--ink);
}

.field {
    padding: 6px 8px;
    border: 1px solid var(--line);
    border-radius: 6px;
}

.message {
    font-size: 14px;
}

/* The tone is error (the default, also when data-tone is left out) or ok. */
.message:not([data-tone]),
.message[data-tone="error"] {
    color: var(--danger);
}

.message[data-tone="ok"] {
    color: var(--good);
}
```
