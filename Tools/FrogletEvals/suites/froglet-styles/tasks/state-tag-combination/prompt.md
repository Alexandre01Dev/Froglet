Write the style sheet `app.moss` of a small web page: tags that a button turns active, where a small active tag is also bold. The screen `app.fletx` below is given and includes it; do not change the screen.

The look, style by style (the screen uses each of these names):
- `box` lays its children in a row, centred across it, with 8px between them and 12px of padding on every side.
- `tag`: 2px of padding at the top and bottom and 8px at the left and right, a border of 1px, solid, of colour `#d4d4d8` on every side, text of colour `#52525b` and weight 400.
  - When `active`: text of colour `#3d63dd`, and the border of that same colour (still 1px, solid).
  - Its `size` is `small` (text of 11px) or `normal` (text of 14px), and `normal` when the screen does not say.
  - A tag that is both `active` and `small` has bold text (weight 700); any other tag keeps weight 400.

`app.fletx`:

```fletx
// Two tags, a small one and a normal one, that a button turns active together. The look comes from app.moss.
include std.dom;
include "app.moss" as s;

export fun App(): Node {
    state lit = false;
    return <div class={s.box}>
        <span id="small" class={s.tag(active: lit, size: TagSize.small)}>new</span>
        <span id="normal" class={s.tag(active: lit)}>featured</span>
        <button id="switch" onClick={fun(e: Event) { lit = !lit; }}>Switch</button>
    </div>;
}
```
