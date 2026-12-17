Write the style sheet `app.moss` of a small web page: a toolbar with a title on the left and two actions on the right. The screen `app.fletx` below is given and includes it; do not change the screen.

The look, style by style (the screen uses each of these names):
- `shell`: 24px of padding on every side.
- `bar` lays its children in a row, pushed apart to both ends (the first at the left, the last at the right) and centred vertically. It is 48px high, with no padding at the top and bottom and 16px at the left and right, a border of 1px, solid, of colour `#e4e4e7` on every side, corners rounded by 8px, and text of colour `#18181b`.
- `title`: text of 18px, weight 600.
- `actions` lays its children in a row with 8px between them.
- `action`: 4px of padding at the top and bottom and 10px at the left and right.

`app.fletx`:

```fletx
// A toolbar: a title on the left, two actions on the right. The look comes from app.moss.
include std.dom;
include "app.moss" as s;

export fun App(): Node {
    return <div class={s.shell}>
        <header id="bar" class={s.bar}>
            <span id="title" class={s.title}>Inbox</span>
            <div id="actions" class={s.actions}>
                <button id="refresh" class={s.action}>Refresh</button>
                <button id="compose" class={s.action}>Compose</button>
            </div>
        </header>
    </div>;
}
```
