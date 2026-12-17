Write the page `app.html` of a small web page, with its script inline: a like button with a count and a reset.

What the page shows, inside one card:
- a button with the id `like` and the text `Like`;
- a paragraph with the id `likes` that shows `Likes: 0` when the page opens;
- a button with the id `reset` and the text `Reset`.

What it does:
- Each click on `Like` adds one to the count: after three clicks the paragraph shows `Likes: 3`.
- A click on `Reset` puts the count back to zero: the paragraph shows `Likes: 0` again, and `Like` counts up from there.

The look: the file `app.css` below sits beside the page. Link it and use its classes; do not change it and do not write any other style. In it, a yes/no variant of a style is a second class. The card uses the class `card`; the `Like` button uses `likeButton`, with the class `liked` added while the count is above zero (and removed at zero); the paragraph uses `count`; the `Reset` button uses `link`.

`app.css`:

```css
/* The look of the like button: the plain CSS twin of froglet-screens' app.moss for this screen. */
:root {
    --ink: #1b2130;
    --accent: #d6336c;
    --panel: #ffffff;
}

.card {
    display: flex;
    flex-direction: column;
    gap: 8px;
    padding: 12px;
    border-radius: 8px;
    background: var(--panel);
    color: var(--ink);
}

.likeButton {
    padding: 6px 12px;
    border-radius: 6px;
    color: var(--ink);
}

.likeButton.liked {
    color: var(--accent);
    font-weight: 700;
}

.count {
    font-size: 18px;
}

.link {
    padding: 2px 6px;
    color: #52525b;
}
```
