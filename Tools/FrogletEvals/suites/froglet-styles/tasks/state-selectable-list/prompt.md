Write the style sheet `app.moss` of a small web page: a list of items of three sizes, of which a click selects one. The screen `app.fletx` below is given and includes it; do not change the screen.

The look, style by style (the screen uses each of these names):
- `list` lays its children in a column, with 4px between them and 8px of padding on every side.
- `item`: 8px of padding at the top and bottom and 12px at the left and right, a white background (`#ffffff`), text of weight 400.
  - When `selected`: a background of `#ddddee` and text of weight 600.
  - Its `size` is one of `small` (text of 12px), `medium` (text of 14px) or `large` (text of 18px), and `medium` when the screen does not say.

`app.fletx`:

```fletx
// Three items of three sizes; a click selects an item (and a second click unselects it).
// The look comes from app.moss.
include std.dom;
include "app.moss" as s;

export fun App(): Node {
    state selected = "";
    return <ul id="list" class={s.list}>
        <li id="small" class={s.item(size: ItemSize.small, selected: selected == "small")}
            onClick={fun(e: Event) { selected = if (selected == "small") "" else "small"; }}>Small</li>
        <li id="medium" class={s.item(selected: selected == "medium")}
            onClick={fun(e: Event) { selected = if (selected == "medium") "" else "medium"; }}>Medium</li>
        <li id="large" class={s.item(size: ItemSize.large, selected: selected == "large")}
            onClick={fun(e: Event) { selected = if (selected == "large") "" else "large"; }}>Large</li>
    </ul>;
}
```
