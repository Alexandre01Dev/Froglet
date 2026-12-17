Write the screen `app.fletx` of a small web page: a shopping list with an add field and a remove button per item.

What the page shows, inside one page block:
- a row holding a text field with the id `new` (an `input` element) and a button with the id `add` and the text `Add`;
- a list with the id `items` (a `ul` element), empty when the page opens. Each item of the list is a `li` element that holds the item's text in a `span` element, then a button with the text `Remove`.

What it does:
- A click on `Add` appends what the field holds, without its leading and trailing spaces, as a new item at the end of the list. When the field is empty or holds only spaces, `Add` does nothing. The field does not need to be emptied after an add.
- A click on the `Remove` button of an item removes that item, and only that one; the others keep their order.
- For example: adding `Milk`, `Bread` and `Eggs`, then removing `Bread`, leaves `Milk` then `Eggs`.

The look: the file `app.moss` below sits beside the screen. Use its styles; do not change it and do not write any other style. The page block uses the style `page`; the row of the field and the button uses `form`; the `Add` button uses `add`; the list uses `list`; each item uses `row`; each `Remove` button uses `remove`.

`app.moss`:

```moss
// The look of the shopping list. Each style is a typed value in app.fletx.
tokens {
    ink: #1b2130
    accent: #15803d
    line: #e4e4e7
}

style page {
    display: flex
    direction: column
    gap: 12px
    padding: 16px
    color: ink
}

style form {
    display: flex
    direction: row
    gap: 8px
}

style list {
    display: flex
    direction: column
    gap: 4px
    padding: 0
    margin: 0
}

style row {
    display: flex
    direction: row
    justify: space-between
    align: center
    padding: 4px 8px
    border: 1px solid line
    radius: 6px
}

style add {
    padding: 4px 12px
    background: accent
    color: #ffffff
    radius: 6px
}

style remove {
    padding: 2px 8px
    color: #b91c1c
}
```
