# Interfaces: `.fletx` markup and typed MOSS

A `.fletx` file is Froglet in which an expression may be markup. Styles are typed MOSS in a `.moss` file.
Each rule below is what the tools do today.

## Where things go
- `.fletx` starts with `include std.dom;`; the screen is `export fun App(): Node { state n = 0; return <div>...</div>; }` and `frog build` writes its page: no HTML file. <!-- doc: Docs/froglet/fletx.md#An application without a page -->
- Silent: markup needs `return` before it, on the same line (`return <div ...>`); without it the build passes and the page throws when it opens (FLET2006). <!-- doc: Tools/FrogletEvals/reports/screens-first-trial.md#with no `return` before its markup builds -->
- Silent: `fun App` without the word `export` builds with no error and no page. <!-- doc: Tools/FrogletEvals/reports/screens-first-trial.md#writes no page and -->
- Styles live in a `.moss` file beside it: `include "app.moss" as s;`, then `class={s.card}`. <!-- doc: Examples/Froglet/fletx/styles/app.fletx#include "app.moss" as s; -->
- No `<style>`, `<script>`, `<link>` element (FLET1912) and no CSS text in `style=`. <!-- doc: Docs/froglet/fletx.md#FLET1912 -->
- One source of styles per element: one `s.name(...)` style, never also a rule of a plain `.css` file. <!-- doc: Tools/FrogletEvals/DESIGN-INTERFACES.md#wins over every variant and state -->
- If a plain `.css` sheet cannot be avoided, wrap it whole in `@layer lf-page { ... }`, or it beats every variant and state. <!-- doc: Tools/FrogletEvals/DESIGN-INTERFACES.md#@layer lf-page -->
- `include "app.moss"` failing with FLET1280 means this `frog` has no MOSS: say so; do not drop the styles. <!-- doc: Docs/froglet/fletx.md#FLET1280 -->
- `frog check` does not read `.fletx`: `frog build --target web <folder> -o <out>` reports its errors. <!-- doc: Docs/froglet/fletx.md#takes `.flet` files only -->

## Markup
- HTML's elements, lower case, always closed: `<br/>`, `<div></div>`. <!-- doc: Docs/froglet/fletx.md#An element is closed -->
- One root element: no fragment `<>...</>` (FLET1910). <!-- doc: Docs/froglet/fletx.md#FLET1910 -->
- `class`, never `className` (FLET1920). <!-- doc: Docs/froglet/fletx.md#FLET1920 -->
- A hole `{x}` shows a String, Int, Float, Node, `List<Node>` or null; never a Bool (FLET1922). <!-- doc: Docs/froglet/fletx.md#FLET1922 -->
- A `var` shown in a hole states its type: `var n: Int = 3;`. <!-- doc: Docs/froglet/fletx.md#write `var n: Int = 3;` -->
- Conditions and lists: `{if (c) a}`, `{if (c) a else b}`, `{for (it in items) key(it.id) <Row row={it}/>}`; no `{c && a}`. <!-- doc: Docs/froglet/fletx.md#These are the only control forms -->
- A component is a function returning `Node`; `<TreeItem it={x} onOpen={f}/>` calls `TreeItem(it: x, onOpen: f)`. <!-- doc: Docs/froglet/fletx.md#Components. -->
- A parameter that takes a function says its whole type, `onOpen: fun(String): Void`, and so does the function given. <!-- doc: Docs/froglet/fletx.md#Functions as arguments -->
- A listener takes the event and a block: `onClick={fun(e: Event) { count += 1; }}`; never a string. <!-- doc: Examples/Froglet/fletx/counter/app.fletx#onClick={fun(e: Event) { count += 1; }} -->

## State
- `state count = 0;` declares state; assigning it (`count += 1;`) rewrites only what reads it. There is no setter. <!-- doc: Docs/froglet/fletx.md#State: `state`, `derived`, `effect`, `store` -->
- A `state` or `derived` that holds text or a list states its type: `state text: String = "";`, `derived shown: List<String> = ...`; without it a member such as `text.trim()` is refused (FLETJS007). <!-- doc: Tools/FrogletEvals/reports/screens-first-trial.md#is refused by the web build -->
- Text members: `toUpper()`, `toLower()`, `trim()`, `contains(...)`, `length`. <!-- doc: Tools/FrogletEvals/reports/screens-first-trial.md#where Froglet has `toUpper` and -->
- Data for a list: `record Item { id: Int, text: String }`, made with `Item(id: 1, text: "a")`. A list state changes by building a new list (`var next: List<Item> = [];`, `next.add(it);`) and assigning it (`items = next;`); `items + [x]` does not exist (FLET1224). <!-- doc: Tools/FrogletEvals/reports/screens-first-trial.md#a list state changed by building a new list and assigning it -->
- Silent: a component's body runs once. A value computed from a state is `derived double = count * 2;`; a plain `var` never updates. <!-- doc: Docs/froglet/fletx.md#A component runs with no observer -->
- `effect { ... }` runs again when a state it read changes. <!-- doc: Docs/froglet/fletx.md#runs now, and again after a state it read changed -->
- Shared state: `store { rows: List<Row> = [] }` at the top of `board.fletx`; others write `include board as board;`, `board.rows()`, `board.setRows(v)`. <!-- doc: Examples/Froglet/fletx/shared-store/board.fletx#store { -->
- Silent: after changing a store's list in place, call `board.touchRows()`, or nothing is redrawn. <!-- doc: Docs/froglet/fletx.md#touchName() -->

## Events
- The event is the name after `on`, lower-cased: `onPointerMove`, `onKeyDown`. <!-- doc: Docs/froglet/fletx.md#the name after `on`, in lower case -->
- Silent: `onDoubleClick` waits for `doubleclick`, which never comes: write `onDblClick`. <!-- doc: Tools/FrogletEvals/DESIGN-INTERFACES.md#`onDoubleClick` -->
- Trap: `onChange` fires when the field is left; `onInput` fires at each key. <!-- doc: Tools/FrogletEvals/DESIGN-INTERFACES.md#`onChange` on a text field -->
- A text field's value at each key: `onInput={fun(e: Event) { text = e.target.value; }}`. <!-- doc: Tools/FrogletEvals/reports/screens-first-trial.md#a text field read at each key with -->
- Silent: `style={...}` takes a `Map<String, String>` whose names nobody checks; a wrong name draws nothing. Use a MOSS style. <!-- doc: Docs/froglet/fletx.md#property names are not checked -->

## A style, as a recipe
- A style is a named value with inputs: no selectors, no cascade; `.card .title`, `a > b`, `a, b { }` do not exist. <!-- doc: Tools/FrogletEvals/DESIGN-INTERFACES.md#A style is not a selector -->

```moss
style item {
    padding: 8px 12px
    :hover { background: #eeeeee }
    variant selected {
        background: #ddddee
        :hover { background: #ccccdd }
    }
    variant size: small | default medium | large {
        small { padding: 4px 8px }
        large { padding: 12px 16px }
    }
    when selected and size.small { font-weight: 600 }
}
```

```froglet
<li class={s.item(selected: it.selected, size: ItemSize.small)}>{it.name}</li>
```

- A yes/no variant is a `Bool` argument, off when left out. <!-- doc: Docs/froglet/fletx.md#A yes/no variant -->
- A choice is an enum named after the style and the variant (`ItemSize`); it takes its `default` when left out. <!-- doc: Docs/froglet/fletx.md#a choice is an enum named after the style and the variant -->
- `when selected and size.small { }` is a combination: a combination beats a variant, a variant beats the base. <!-- doc: Docs/froglet/fletx.md#three cascade layers -->
- Silent: a variant beats the base's `:hover`; say `:hover` again inside the variant, as above. <!-- doc: Tools/FrogletEvals/DESIGN-INTERFACES.md#A variant wins over the base's `:hover` -->
- `style icon-button extends button { }` inherits the parent's variants and `when` blocks. <!-- doc: Site/attic/examples/by-example/moss/extends-variants/app.moss#`extends` inherits -->
- An ancestor's style: `when in pane(focused) { color: #1b2130 }`. <!-- doc: Site/attic/examples/by-example/moss/when-in/app.moss#when in pane(focused) -->
- Elements by tag go in one `page { body { ... } a { ... } }` block. <!-- doc: Froglet.Registry/Web/Ui/site.moss#the page: elements by their tag -->

## Properties: MOSS's names today
- Write `radius`, `direction`, `wrap`, `justify`, `align`, `shrink`, `shadow`. <!-- doc: Tools/FrogletEvals/DESIGN-INTERFACES.md#MOSS has its own short names -->
- `border-radius`, `flex-direction`, `align-items`, `justify-content`, `flex-wrap`, `box-shadow` are refused (LF1101). <!-- doc: Tools/FrogletEvals/DESIGN-INTERFACES.md#Refused as unknown (LF1101) -->
- A property outside the registry is refused (LF1101): `text-shadow`, `object-fit`, `background-size`, `font-feature-settings`. <!-- doc: Site/attic/examples/by-example/moss/unknown-property-oops/expected.txt#text-shadow -->
- `grid-template-columns` is written `grid: 1fr 1fr`. <!-- doc: Tools/FrogletEvals/DESIGN-INTERFACES.md#under the name `grid` -->
- `/` divides: no `font: 600 13px/1.4 Inter`, no `grid-column: 1 / -1`; set `font-size` and `line-height` apart. <!-- doc: Tools/FrogletEvals/DESIGN-INTERFACES.md#`/` is a division -->
- `direction` is the flex direction: `direction: rtl` is refused. <!-- doc: Tools/FrogletEvals/DESIGN-INTERFACES.md#`direction` is `flex-direction` -->
- Trap: `:focus` means keyboard focus; `:focus-visible` is refused (LF1014); focus by any means is `:focused`. <!-- doc: Tools/FrogletEvals/DESIGN-INTERFACES.md#written `:focused` -->
- No `var(--name)` and no `color-mix()`: a token by its name. <!-- doc: Tools/FrogletEvals/DESIGN-INTERFACES.md#A token by its name -->

## Tokens, breakpoints, themes, platforms

```moss
tokens {
    color.text: #1b2130
    color.accent: #3d63dd
    space.small: 4px
}

style link {
    color: color.accent
    padding: space.small
    :hover { color: color.text }
}

style card {
    color: #111111
    background: #ffffff
    @dark {
        color: #eeeeee
        background: #000000
        :hover { color: #ffffff }
    }
}

breakpoints {
    xs: 0px
    sm: 641px
    md: 761px
    lg: 901px
    xl: 1101px
}

style pkgLayout {
    display: grid
    grid: minmax(0, 1fr) 300px
    gap: 32px
    align: start
    @xs { grid: 1fr }
    @sm { grid: 1fr }
    @md { grid: 1fr }
}
```

- A token is named once in `tokens { }` and used by its name: `color: color.accent`. <!-- doc: Site/attic/examples/by-example/moss/tokens/app.moss#Tokens name values once -->
- `tokens @dark { }` restates tokens for the dark theme; `@dark { }` inside a style. <!-- doc: Froglet.Registry/Web/Ui/site.moss#tokens @dark -->
- Silent: a breakpoint is a range. `@md` holds from 761px up to the next breakpoint only; for "narrower than 901px" write `@xs`, `@sm` and `@md`, as above. <!-- doc: Tools/FrogletEvals/DESIGN-INTERFACES.md#A named breakpoint is a range -->
- `@windows`, `@macos`, `@linux`, `@android`, `@ios` are the native host's system; a browser is `@web`; `@native` is the native build. <!-- doc: Tools/FrogletEvals/DESIGN-INTERFACES.md#`@windows` selects FrogLight on Windows -->
- `@mobile`, `@tablet`, `@desktop` are the device's form as the host names it, not a width. <!-- doc: Tools/FrogletEvals/DESIGN-INTERFACES.md#the form of the device as the host names it -->
- When two blocks set one property, a fixed order decides, not the order written: on an Android phone `@mobile` beats `@android`. <!-- doc: Tools/FrogletEvals/DESIGN-INTERFACES.md#`@mobile` wins over `@android` -->
- A phone and a desktop screen: give the style `@mobile { }` blocks; change the layout with `Item.mobile.fletx` beside `Item.fletx`. <!-- doc: Docs/froglet/fletx.md#Variants by the device's form -->
- `Item.mobile.fletx` keeps the same parameters and result as `Item.fletx`, or it does not compile (FLET1935). <!-- doc: Docs/froglet/fletx.md#FLET1935 -->
- `name.web.fletx` and `name.native.fletx` replace `name.fletx` for one target. <!-- doc: Docs/froglet/fletx.md#`name.web.fletx` and `name.native.fletx` replace -->
