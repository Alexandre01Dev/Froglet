Write the style sheet `app.moss` of a small web page: a gallery of tiles on a grid of three equal columns, whose first tile is featured. The screen `app.fletx` below is given and includes it; do not change the screen.

The look:
- The page's `body` element has no margin and a background of `#fafafa`.
- `gallery` is a grid of three columns of equal width, with 12px between its rows and between its columns. It is 600px wide, with 16px of padding on every side.
- `tile`: 8px of padding on every side, corners rounded by 4px, a white background (`#ffffff`), text of colour `#18181b`.
- `featuredTile` is a tile (it has everything `tile` has), plus a border of 2px, solid, of colour `#15803d` on every side, and bold text (weight 700).

`app.fletx`:

```fletx
// A gallery of tiles on a three-column grid; the first tile is a featured one. The look comes from app.moss.
include std.dom;
include "app.moss" as s;

export fun App(): Node {
    return <main id="gallery" class={s.gallery}>
        <div id="first" class={s.featuredTile}>Pond</div>
        <div id="second" class={s.tile}>Lily</div>
        <div id="third" class={s.tile}>Reed</div>
        <div id="fourth" class={s.tile}>Stone</div>
    </main>;
}
```
