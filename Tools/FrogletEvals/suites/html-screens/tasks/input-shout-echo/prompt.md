Write the page `app.html` of a small web page, with its script inline: a text field echoed in capitals, with its length.

What the page shows, inside one card:
- a text field with the id `text` (an `input` element), empty when the page opens;
- a paragraph with the id `shout` that shows what the field holds, in upper case;
- a paragraph with the id `length` that shows how many characters the field holds, as `<n> characters`.

What it does, as the person types (at each key, not only when they leave the field):
- When the page opens, `shout` is empty and `length` shows `0 characters`.
- With `Froglet rocks` typed in the field, `shout` shows `FROGLET ROCKS` and `length` shows `13 characters`.
- With the field emptied again, `shout` is empty and `length` shows `0 characters`.

The look: the file `app.css` below sits beside the page. Link it and use its classes; do not change it and do not write any other style. The card uses the class `card`; the field uses `field`; the `shout` paragraph uses `shout`; the `length` paragraph uses `hint`.

`app.css`:

```css
/* The look of the echo screen: the plain CSS twin of froglet-screens' app.moss for this screen. */
:root {
    --ink: #1b2130;
    --muted: #6b6b75;
    --line: #d4d4d8;
}

.card {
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

.shout {
    font-size: 24px;
    font-weight: 700;
}

.hint {
    color: var(--muted);
    font-size: 13px;
}
```
