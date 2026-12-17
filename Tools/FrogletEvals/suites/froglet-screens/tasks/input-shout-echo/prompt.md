Write the screen `app.fletx` of a small web page: a text field echoed in capitals, with its length.

What the page shows, inside one card:
- a text field with the id `text` (an `input` element), empty when the page opens;
- a paragraph with the id `shout` that shows what the field holds, in upper case;
- a paragraph with the id `length` that shows how many characters the field holds, as `<n> characters`.

What it does, as the person types (at each key, not only when they leave the field):
- When the page opens, `shout` is empty and `length` shows `0 characters`.
- With `Froglet rocks` typed in the field, `shout` shows `FROGLET ROCKS` and `length` shows `13 characters`.
- With the field emptied again, `shout` is empty and `length` shows `0 characters`.

The look: the file `app.moss` below sits beside the screen. Use its styles; do not change it and do not write any other style. The card uses the style `card`; the field uses `field`; the `shout` paragraph uses `shout`; the `length` paragraph uses `hint`.

`app.moss`:

```moss
// The look of the echo screen. Each style is a typed value in app.fletx.
tokens {
    ink: #1b2130
    muted: #6b6b75
    line: #d4d4d8
}

style card {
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

style shout {
    font-size: 24px
    font-weight: 700
}

style hint {
    color: muted
    font-size: 13px
}
```
