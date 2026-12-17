Write the page `app.html` of a small web page, with its script inline: a list of fruits filtered by a search field.

The fruits, in this order: `Apple`, `Banana`, `Cherry`, `Grape`, `Mango`.

What the page shows, inside one page block:
- a search field with the id `search` (an `input` element), empty when the page opens;
- a paragraph with the id `matches` that shows how many fruits match, as `<n> matches` (`5 matches`, `2 matches`, `0 matches`);
- a list with the id `fruits` (a `ul` element) with one `li` element per matching fruit, holding only the fruit's name, in the order above;
- only while no fruit matches: a paragraph with the id `empty` and the text `No fruit matches.`

What it does, as the person types (at each key, not only when they leave the field):
- A fruit matches when its name contains what the field holds, without its leading and trailing spaces, whatever the case: `an` keeps `Banana` and `Mango`; `AP` keeps `Apple` and `Grape`. An empty field keeps all five.
- `zz` keeps none: the list is empty, `matches` shows `0 matches`, and the `empty` paragraph shows.

The look: the file `app.css` below sits beside the page. Link it and use its classes; do not change it and do not write any other style. The page block uses the class `page`; the field uses `search`; the list uses `list`; each fruit uses `fruit`; the `matches` and `empty` paragraphs use `note`.

`app.css`:

```css
/* The look of the fruit search: the plain CSS twin of froglet-screens' app.moss for this screen. */
:root {
    --ink: #1b2130;
    --muted: #6b6b75;
    --line: #d4d4d8;
}

.page {
    display: flex;
    flex-direction: column;
    gap: 8px;
    padding: 16px;
    color: var(--ink);
}

.search {
    padding: 6px 8px;
    border: 1px solid var(--line);
    border-radius: 6px;
}

.list {
    display: flex;
    flex-direction: column;
    gap: 2px;
    padding: 0;
    margin: 0;
}

.fruit {
    padding: 4px 8px;
}

.note {
    color: var(--muted);
    font-size: 13px;
}
```
