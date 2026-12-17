Write the screen `app.fletx` of a small web page: three tabs, of which one is shown.

What the page shows, inside one block:
- a bar of three buttons: the id `tab-1` with the text `Overview`, the id `tab-2` with the text `Specs`, the id `tab-3` with the text `Reviews`;
- under the bar, a panel with the id `panel` that shows the text of the current tab:
  - `Overview`: `A small green frog.`
  - `Specs`: `Weight: 20 g.`
  - `Reviews`: `Five stars.`

What it does:
- When the page opens, the current tab is `Overview`.
- A click on a tab's button makes it the current tab: the panel shows its text.
- The current tab's button looks active; the two others do not.

The look: the file `app.moss` below sits beside the screen. Use its styles; do not change it and do not write any other style. The block uses the style `tabs`; the bar uses `bar`; each tab's button uses `tab`, with its `active` variant on for the current tab only; the panel uses `panel`.

`app.moss`:

```moss
// The look of the tabs. Each style is a typed value in app.fletx.
tokens {
    ink: #1b2130
    muted: #6b6b75
    accent: #3d63dd
}

style tabs {
    display: flex
    direction: column
    gap: 8px
    padding: 16px
    color: ink
}

style bar {
    display: flex
    direction: row
    gap: 4px
}

style tab {
    padding: 6px 12px
    color: muted
    font-weight: 400
    variant active {
        color: accent
        font-weight: 700
    }
}

style panel {
    padding: 12px
}
```
