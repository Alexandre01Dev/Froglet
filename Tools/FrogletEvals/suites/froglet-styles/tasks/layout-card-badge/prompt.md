Write the style sheet `app.moss` of a small web page: a card with a title and badges. The screen `app.fletx` below is given and includes it; do not change the screen.

The look, style by style (the screen uses each of these names):
- `card` lays its children in a column, with 8px between them, 12px of padding on every side, corners rounded by 8px, and a white background (`#ffffff`).
- `title`: text of 18px, weight 600.
- `badge`: 2px of padding at the top and bottom and 10px at the left and right, corners rounded by 999px, text of weight 400.
  - It is bold (weight 700) when `strong`; not bold otherwise.
  - Its `tone` is one of `plain`, `green` or `amber`, and `plain` when the screen does not say:
    - `plain`: background `#e4e4e7`, text `#18181b`;
    - `green`: background `#dcfce7`, text `#166534`;
    - `amber`: background `#fef3c7`, text `#92400e`.

`app.fletx`:

```fletx
// A card with a title and three badges. The look comes from app.moss.
include std.dom;
include "app.moss" as s;

export fun App(): Node {
    return <div id="card" class={s.card}>
        <h2 id="title" class={s.title}>Release 1.4</h2>
        <span id="plain" class={s.badge}>draft</span>
        <span id="green" class={s.badge(strong: true, tone: BadgeTone.green)}>passed</span>
        <span id="amber" class={s.badge(tone: BadgeTone.amber)}>pending</span>
    </div>;
}
```
