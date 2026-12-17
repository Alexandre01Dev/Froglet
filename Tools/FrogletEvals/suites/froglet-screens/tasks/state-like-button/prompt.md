Write the screen `app.fletx` of a small web page: a like button with a count and a reset.

What the page shows, inside one card:
- a button with the id `like` and the text `Like`;
- a paragraph with the id `likes` that shows `Likes: 0` when the page opens;
- a button with the id `reset` and the text `Reset`.

What it does:
- Each click on `Like` adds one to the count: after three clicks the paragraph shows `Likes: 3`.
- A click on `Reset` puts the count back to zero: the paragraph shows `Likes: 0` again, and `Like` counts up from there.

The look: the file `app.moss` below sits beside the screen. Use its styles; do not change it and do not write any other style. The card uses the style `card`; the `Like` button uses `likeButton`, with its `liked` variant on while the count is above zero (and off at zero); the paragraph uses `count`; the `Reset` button uses `link`.

`app.moss`:

```moss
// The look of the like button. Each style is a typed value in app.fletx.
tokens {
    ink: #1b2130
    accent: #d6336c
    panel: #ffffff
}

style card {
    display: flex
    direction: column
    gap: 8px
    padding: 12px
    radius: 8px
    background: panel
    color: ink
}

style likeButton {
    padding: 6px 12px
    radius: 6px
    color: ink
    variant liked {
        color: accent
        font-weight: 700
    }
}

style count {
    font-size: 18px
}

style link {
    padding: 2px 6px
    color: #52525b
}
```
