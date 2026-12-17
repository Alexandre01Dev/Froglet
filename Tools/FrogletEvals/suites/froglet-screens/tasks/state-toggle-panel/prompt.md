Write the screen `app.fletx` of a small web page: a details panel that a button shows and hides.

What the page shows, inside one box:
- a button with the id `toggle`;
- a panel with the id `details` and the text `Shipping takes 3 days.`, only while it is open.

What it does:
- When the page opens, the panel is closed (not shown) and the button reads `Show details`.
- A click on the button opens the panel, and the button then reads `Hide details`.
- Another click closes it again (the button reads `Show details`), and so on.

The look: the file `app.moss` below sits beside the screen. Use its styles; do not change it and do not write any other style. The box uses the style `box`; the button uses `toggle`; the panel uses `panel`.

`app.moss`:

```moss
// The look of the details panel. Each style is a typed value in app.fletx.
tokens {
    ink: #1b2130
    accent: #3d63dd
    line: #e4e4e7
}

style box {
    display: flex
    direction: column
    gap: 8px
    padding: 16px
    color: ink
}

style toggle {
    padding: 6px 12px
    radius: 6px
    background: accent
    color: #ffffff
}

style panel {
    padding: 12px
    border: 1px solid line
    radius: 8px
}
```
