Write the page `app.html` of a small web page, with its script inline: a details panel that a button shows and hides.

What the page shows, inside one box:
- a button with the id `toggle`;
- a panel with the id `details` and the text `Shipping takes 3 days.`, only while it is open.

What it does:
- When the page opens, the panel is closed (not shown) and the button reads `Show details`.
- A click on the button opens the panel, and the button then reads `Hide details`.
- Another click closes it again (the button reads `Show details`), and so on.

The look: the file `app.css` below sits beside the page. Link it and use its classes; do not change it and do not write any other style. The box uses the class `box`; the button uses `toggle`; the panel uses `panel`.

`app.css`:

```css
/* The look of the details panel: the plain CSS twin of froglet-screens' app.moss for this screen. */
:root {
    --ink: #1b2130;
    --accent: #3d63dd;
    --line: #e4e4e7;
}

.box {
    display: flex;
    flex-direction: column;
    gap: 8px;
    padding: 16px;
    color: var(--ink);
}

.toggle {
    padding: 6px 12px;
    border-radius: 6px;
    background: var(--accent);
    color: #ffffff;
}

.panel {
    padding: 12px;
    border: 1px solid var(--line);
    border-radius: 8px;
}
```
