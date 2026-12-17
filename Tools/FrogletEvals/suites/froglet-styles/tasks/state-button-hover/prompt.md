Write the style sheet `app.moss` of a small web page: a plain button and a dangerous one, each with its own colour under the pointer. The screen `app.fletx` below is given and includes it; do not change the screen.

The look, style by style (the screen uses each of these names):
- `row` lays its children in a row, centred across it, with 8px between them and 16px of padding on every side.
- `button`: 6px of padding at the top and bottom and 12px at the left and right, corners rounded by 6px, white text (`#ffffff`), a background of `#3d63dd`, and `#2f4fb8` while the pointer is over it.
  - When `danger`: a background of `#b91c1c`, and `#991b1b` while the pointer is over it (never the plain button's colours).

`app.fletx`:

```fletx
// Two buttons, a plain one and a dangerous one. The look comes from app.moss.
include std.dom;
include "app.moss" as s;

export fun App(): Node {
    state clicks = 0;
    return <div id="row" class={s.row}>
        <button id="save" class={s.button} onClick={fun(e: Event) { clicks += 1; }}>Save</button>
        <button id="delete" class={s.button(danger: true)} onClick={fun(e: Event) { clicks += 1; }}>Delete</button>
        <span id="clicks">{clicks}</span>
    </div>;
}
```
