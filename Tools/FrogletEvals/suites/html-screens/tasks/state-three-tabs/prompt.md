Write the page `app.html` of a small web page, with its script inline: three tabs, of which one is shown.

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

The look: the file `app.css` below sits beside the page. Link it and use its classes; do not change it and do not write any other style. In it, a yes/no variant of a style is a second class. The block uses the class `tabs`; the bar uses `bar`; each tab's button uses `tab`, with the class `active` added for the current tab only; the panel uses `panel`.

`app.css`:

```css
/* The look of the tabs: the plain CSS twin of froglet-screens' app.moss for this screen. */
:root {
    --ink: #1b2130;
    --muted: #6b6b75;
    --accent: #3d63dd;
}

.tabs {
    display: flex;
    flex-direction: column;
    gap: 8px;
    padding: 16px;
    color: var(--ink);
}

.bar {
    display: flex;
    flex-direction: row;
    gap: 4px;
}

.tab {
    padding: 6px 12px;
    color: var(--muted);
    font-weight: 400;
}

.tab.active {
    color: var(--accent);
    font-weight: 700;
}

.panel {
    padding: 12px;
}
```
