Write the screen `app.fletx` of a small web page: a stepper that counts between 0 and 5.

What the page shows, in one row:
- a button with the id `minus` and the text `-`;
- the value, in an element with the id `value`, which shows `0` when the page opens;
- a button with the id `plus` and the text `+`.

What it does:
- A click on `+` adds one to the value and a click on `-` takes one away, but the value never goes below 0 nor above 5: at 0, `-` does nothing; at 5, `+` does nothing.
- A button that can do nothing at the moment looks disabled: `-` while the value is 0, `+` while it is 5.

The look: the file `app.moss` below sits beside the screen. Use its styles; do not change it and do not write any other style. The row uses the style `row`; both buttons use `step`, with its `off` variant on while that button can do nothing (and off otherwise); the value uses `value`.

`app.moss`:

```moss
// The look of the stepper. Each style is a typed value in app.fletx.
tokens {
    ink: #1b2130
    accent: #3d63dd
}

style row {
    display: flex
    direction: row
    align: center
    gap: 12px
    padding: 12px
    color: ink
}

style step {
    width: 32px
    height: 32px
    radius: 16px
    background: accent
    color: #ffffff
    variant off {
        opacity: 0.4
    }
}

style value {
    font-size: 20px
    font-weight: 600
}
```
