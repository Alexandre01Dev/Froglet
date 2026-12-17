Write the screen `app.fletx` of a small web page: a form of two fields, with an error line until both are filled.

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

The look: the file `app.moss` below sits beside the screen. Use its styles; do not change it and do not write any other style. The form block uses the style `form`; both fields use `field`; the message line uses `message`, with its `tone` set to `error` for the `error` line and to `ok` for the `ready` line.

`app.moss`:

```moss
// The look of the contact form. Each style is a typed value in app.fletx.
tokens {
    ink: #1b2130
    danger: #b91c1c
    good: #15803d
    line: #d4d4d8
}

style form {
    display: flex
    direction: column
    gap: 8px
    padding: 16px
    color: ink
}

style field {
    padding: 6px 8px
    border: 1px solid line
    radius: 6px
}

style message {
    font-size: 14px
    variant tone: default error | ok {
        error { color: danger }
        ok { color: good }
    }
}
```
