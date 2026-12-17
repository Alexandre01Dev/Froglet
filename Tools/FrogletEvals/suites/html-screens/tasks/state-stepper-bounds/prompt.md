Write the page `app.html` of a small web page, with its script inline: a stepper that counts between 0 and 5.

What the page shows, in one row:
- a button with the id `minus` and the text `-`;
- the value, in an element with the id `value`, which shows `0` when the page opens;
- a button with the id `plus` and the text `+`.

What it does:
- A click on `+` adds one to the value and a click on `-` takes one away, but the value never goes below 0 nor above 5: at 0, `-` does nothing; at 5, `+` does nothing.
- A button that can do nothing at the moment looks disabled: `-` while the value is 0, `+` while it is 5.

The look: the file `app.css` below sits beside the page. Link it and use its classes; do not change it and do not write any other style. In it, a yes/no variant of a style is a second class. The row uses the class `row`; both buttons use `step`, with the class `off` added while that button can do nothing (and removed otherwise); the value uses `value`.

`app.css`:

```css
/* The look of the stepper: the plain CSS twin of froglet-screens' app.moss for this screen. */
:root {
    --ink: #1b2130;
    --accent: #3d63dd;
}

.row {
    display: flex;
    flex-direction: row;
    align-items: center;
    gap: 12px;
    padding: 12px;
    color: var(--ink);
}

.step {
    width: 32px;
    height: 32px;
    border-radius: 16px;
    background: var(--accent);
    color: #ffffff;
}

.step.off {
    opacity: 0.4;
}

.value {
    font-size: 20px;
    font-weight: 600;
}
```
