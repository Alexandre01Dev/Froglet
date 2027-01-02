# `.fletx`: components, state and styles in Froglet

A `.fletx` file is a Froglet file in which an expression may be markup, as `.tsx` is to TypeScript. It compiles to
`std.dom` calls: the same file builds for a browser (`frog build --target web`) and for LilyFrame's native host
(`frog build --lib`). A page can still be plain HTML and CSS with a Froglet script beside it ([dom.md](dom.md)); the two
ways mix, and there is one runtime. For a page that a program in another language opens, fills and listens to, a game's
for one, there is nothing more to write: `frog embed` ([embed.md](embed.md)).

```froglet
include std.dom;
include "styles/app.moss" as s;

record Tree { pid: String, name: String, processes: Int, selected: Bool }

fun TreeItem(it: Tree, onOpen: fun(String): Void): Node {
    return <div class={s.item(selected: it.selected)} data-pid={it.pid}>
        <span class="name">{it.name}</span>
        <span class="procs"><b>{it.processes}</b> processes</span>
        <button class="go" onClick={fun(e: Event) { onOpen(it.pid); }}>Open</button>
    </div>;
}

export fun App(): Node {
    state trees: List<Tree> = [];
    return <main class={s.page}>
        <h1>Trees</h1>
        <div class="list">{for (it in trees) key(it.pid) <TreeItem it={it} onOpen={fun(pid: String): Void { send("open", pid); }}/>}</div>
    </main>;
}
```

`frog build` of this file writes the page too: an application needs no HTML file and no CSS file.

## Markup

- **Where.** Only in `.fletx` files. A `<` followed by a letter starts a tag where an expression may start (after
  `return`, `=`, `(`, `,`, `=>`, a keyword); after a value it compares or opens type arguments, as everywhere
  (`a < b`, `List<Node>`). Write a comparison with spaces around `<`.
- **Elements.** HTML's own, lower-case, and SVG's inside `<svg>`. An element is closed: `<br/>`, `<div></div>`.
  A name the standard does not have is an error (FLET1913). `script`, `style`, `iframe`, `frame`, `object`, `embed`,
  `base`, `meta`, `link`, `template` and the document's own parts are refused (FLET1912).
- **SVG components.** A root only SVG has (`<g>`, `<path>`, `<rect>`, `<text>`, `<marker>`…) is read as inside an
  `<svg>`: a component may return one, for an `<svg>` elsewhere to show (a graph's node: `<g transform={…}><rect/>
  <text>{label}</text></g>`). Its template is written inside an `<svg data-fx-svg>`, so that the page's parser makes
  SVG elements, and the clone leaves that wrapper out. A name both have (`<a>`, `<title>`) is HTML's at a root. The
  runtimes refuse a `<title>` in the page, SVG's included (a tooltip is then an element of the page's own).
- **Components.** A tag whose name starts with an upper-case letter (or holds a dot: `<ui.Button/>`) is a call:
  `<TreeItem it={x} onOpen={f}/>` is `TreeItem(it: x, onOpen: f)`. A component is a function that returns a `Node`
  (or an `Element`); an attribute without a value is `true`; content between its tags is passed as
  `children: List<Node>`. Arguments are checked as any call's are.
- **Values.** `{expression}` of type `String`, `Int`, `Float`, a node (`Node`, `Element`, `Text`,
  `DocumentFragment`), `List<Node>`, `List<Element>`, or one of these or `null` (which shows nothing). A string is
  always a text node: nothing in a value is ever read as markup. Any other type is an error (FLET1922), a `Bool`
  included. The type must be known where the value is shown. A `const`, a `state` and a `derived` value keep the type of
  their (first) value; a `var` declared without a type keeps none when it holds an `Int`, a `Float` or a `Bool`
  (`var n = 3;` then `{n}` is FLET1922: write `var n: Int = 3;`).
- **`{if (c) a}`, `{if (c) a else b}`** show one or the other; **`{for (x in xs) key(k) a}`** shows `a` for each
  item, `key(k)` optional. These are the only control forms; `{/* a comment */}` shows nothing.
- **Text** is trimmed as JSX trims it: a line break and the blanks around it are layout, blanks inside a line are
  text. `&amp; &lt; &gt; &quot; &apos; &nbsp; &#N; &#xN;` are read; `{` `}` `<` in text are written `{"{"}`.
- **Attributes.** The element's own, the global ones, `data-*` and `aria-*`, lower-case (`class`, not `className`:
  FLET1920). A value is a string or `{expression}`: a `String`, an `Int`, a `Float`, a `Bool`, a `Style`
  ([below](#styles-moss)) or a `String?` (`null` removes the attribute). A `Bool` puts the attribute or takes it
  away (`hidden={x}`); on `aria-*` and `data-*` it writes `true` or `false`. `style={…}` takes a
  `Map<String, String>` of CSS properties, and follows what it reads as the others do: a property it gives no more is
  taken away; `value={…}` sets the control's value.
- **Functions as arguments.** A component's parameter that takes a function says its whole type
  (`onOpen: fun(String): Void`), and the function given says the same (`fun(pid: String): Void { … }`): Froglet
  compares function signatures exactly.
- **Events.** `onClick={listener}` is `addEventListener("click", listener)`: the name after `on`, in lower case
  (`onPointerMove`, `onKeyDown`). An event whose name is not written so is `onEvent("my-event", listener)`. There
  are no modifiers: call `e.preventDefault()` in the listener. An event takes a function, never a string (FLET1919).
- **Addresses.** A literal `javascript:`, `vbscript:` or `data:text/html` address is refused (FLET1921). What a
  script puts there at run time is checked by the host as before (FLET3305, FLET3306): compiling does not replace
  those checks.

| Code | What |
|---|---|
| FLET1910 | a fragment (`<>…</>`): give the markup one root element |
| FLET1911 | markup nested more than 128 elements deep |
| FLET1912 | an element markup refuses (`script`, `style`, `iframe`…) |
| FLET1913 | an element HTML (or SVG, inside `<svg>`) does not have, or an HTML name not in lower case |
| FLET1914 | a tag, an attribute's value or a hole left open; a closing tag that names another element |
| FLET1915 | a `<`, a `}` or an unknown `&name;` in text |
| FLET1916 | a hole that cannot be read: `{if x}`, an empty attribute value |
| FLET1917 | a tag that cannot be read: an attribute twice, a value that is neither a string nor `{…}` |
| FLET1918 | `onEvent` without the event's name as a string, then its listener |
| FLET1919 | an event given a string, or written `onclick` |
| FLET1920 | an attribute the element does not have; `className` |
| FLET1921 | a literal script address |
| FLET1922 | a value markup cannot show, or whose type is not known where it is used |

## What it compiles to

The lexer reads the markup, checks it, and hands the parser ordinary Froglet: calls to `std.ui`, a module written
in Froglet over `std.dom` that the compiler carries (`Froglet/StandardLibrary/Ui/StandardUiSource.cs`).

- **The fixed part of each root element is a `<template>`**, named after its content (`fx-` and twelve hex digits),
  so the same markup is one template. At run time: one clone, then only the holes are filled.
- An element that has a hole carries `data-fx`; a hole among other children is a `<template data-fx>` placeholder.
  `std.ui` finds them with one `querySelectorAll("[data-fx]")`, in document order.
- `fx_c`, `fx_a` and the other calls whose function depends on the value's type are picked by the compiler
  (`fx_cS` for a String, `fx_cN` for a node, `fx_cOS` for a `String?`): Froglet's overloads are disjoint and the C
  backend takes no generic function.

**The page.** A page that names a `.fletx` script holds its templates: `frog build --target web <site>` puts them
in each page, `frog build --target web app.flet` puts those of the screens the program imports in the program's page
(with the style sheets of their `.moss` files beside it), and `frog build --lib logic.fletx --page page.html` puts them
in a page for the native host, between `<!--fletx-templates-->` marks the next build finds. `frog build --bytecode`
writes them, and the style sheets of the `.moss` files, beside the program (`<name>.templates.html`), for whoever puts it
in a page. A template missing at run time
fails with FLET3307.

**An application without a page.** A `.fletx` file that exports `fun App(): Node` is an application: unless it
declares `start` itself, it gets `export fun start() { document.body.append(App()); }`, and the build writes its
page: `<name>.html` beside the built script on the web, beside the entry natively (or where `--page` says). The page
links the `.css` files beside it and the style sheets of the `.moss` files the application includes.

## State: `state`, `derived`, `effect`, `store`

A component's function runs once. What changes afterwards is state, and only what read it is rewritten: there is no
virtual tree, no `setCount`, no list of dependencies.

```froglet
export fun Counter(): Node {
    state count = 0;
    derived double = count * 2;                       // computed again when read after count changed
    effect { console.log("clicks: " + str(count)); }  // run again when what it reads changes
    return <button onClick={fun(e: Event) { count += 1; }}>Clicks: {count} (double: {double})</button>;
}
```

The button is made once; each click rewrites the two texts that read `count`.

- **`state name = value`** (or `state name: Type = value`) declares a variable whose reads and writes are known.
  Reading it while a hole, an `effect` or a `derived` is being computed makes that one depend on it; assigning it
  queues what read it. Dependencies are found at run time, so they follow the state through functions, files and
  stores.
- **`derived name = expression`** is computed when it is read after one of the states it read changed, and kept
  until then. It is never assigned (FLET1932).
- **`effect { … }`** runs now, and again after a state it read changed. Effects made while a component's markup is
  shown end when that markup is replaced.
- **Writes are applied together.** An assignment queues the effects; they run once at the next flush: a timer of
  0 ms set by the first write, or `flush()` (from `std.ui`) to see the page changed at once. Several writes in one
  listener rewrite the page once.
- **A hole follows the states its expression may read**: one it reads, a function that reads one (found across the
  program, by name), a function held in a variable. Other holes are filled once and cost nothing afterwards.
- **A component runs with no observer**: what its body reads outside its markup makes nothing depend on it.
- **`{for (x in xs) key(k) …}` over a state keeps each item's nodes by its key**: a new item is rendered, an item
  whose value changed (its `str`) is rendered again, a gone one is removed, the others keep their nodes and only
  those out of order are moved. Without `key` the key is the position. An item that reads a state to be made, as in
  `{for (i in 0..3) <Word text={words()[i]}/>}`, is rendered again when that state changes.
- **`store { name: Type = value … }`** at the top of a file declares shared state: the file is the store. Each field
  is read with `name()`, written with `setName(value)` (which does nothing when the value is the one it holds: equal
  records and strings, the same list), and said changed with `touchName()` after it was changed in place (a list
  added to). Another file reaches it as a module: `include board as board;` then `board.rows()`.

Rules: a state's name cannot be taken by another variable or parameter where it is visible (FLET1931); a state is
assigned in a statement of its own, not inside an expression (FLET1933: a listener written with `=>` takes a block);
`state` and `derived` are given their value where they are declared, an `effect` and a `store` are closed
(FLET1934). `state`, `derived`, `effect` and `store` are words only at the start of a statement of a `.fletx` file:
they stay ordinary names everywhere else.

Costs: a state is one Int and its variable; a dependency is one entry in two lists; an effect that read no state is
ended as soon as it has run. If an effect fails, the page logs it as any listener's failure and the next flush
starts clean.

## Styles: MOSS

`include "styles/app.moss" as s;` gives the file's styles as typed values (`frog` built with LilyFrame's MOSS
compiler; without it the include reports FLET1280).

- `s.card` is a `Style` (std.ui's type, not a string): `class={s.card}`, `element.className = className(s.card)`,
  `addStyle(element, s.card)`, `removeStyle(element, s.card)`.
- A style with variants takes them by name: `s.item(selected: it.selected, size: ItemSize.small)`. A yes/no variant
  is a `Bool`, off when left out; a choice is an enum named after the style and the variant (`ItemSize`), and takes
  its default when left out. A name or a value that does not exist does not compile.
- `s.tokens.colorText` reads a token's CSS text.
- The build writes the CSS (`app.css` for `app.moss`) beside the page, in three cascade layers (base, variants,
  combinations): a variant always wins over the base and a combination over a variant.

### The class names

A class is named by what it declares, not by its style: `card` gives `lf-` and twelve digits for each of its declarations, and
nothing in the page is called `card`. So two `.moss` files may each have a `card`, and a declaration written twice is one
class. Where a style counts on the order of its own rules (a breakpoint over what the style says outside it, `padding-left` over
`padding`, `:active` over `:hover`), the names of those rules hold the whole group, and only a style that says the same group
shares them: the order of a page's sheets changes nothing. A breakpoint counts as its width, so `wide` may be 700px in one file and
500px in another. The frames of an animation keep its name and end with a hash of them: `rise` is `lf-kf-rise-d83fc2`.

**The names change when the style changes: never write one in a script, a style sheet or a test.** A frog built from this
repository before 23 December 2026 wrote `.moss-card`; what looked for it finds nothing now, and nothing at build time says so.
Give the part a name of its own instead:

```fletx
export fun App(): Node {
    return <section class={s.card} data-part="card"><h1>Tea</h1></section>;
}
```

| Before | Now |
| --- | --- |
| `document.querySelector(".moss-card")` | `document.querySelector("[data-part=card]")` |
| `.moss-card { … }` in a style sheet of yours | `[data-part=card] { … }` |
| `page.locator(".moss-card")` in a test | `page.locator("[data-part=card]")` |
| `element.classList.add("moss-card-active")` | `element.className = className(s.card(active: true))` |
| `event.animationName == "rise"` | the element the event is on (`event.target`): the name has a hash |

`Examples/Froglet/moss-names` is this example, whole. A sheet of your own that has no layer wins over the classes of a `.moss`
file, whatever its selector: they are in layers.

### An element without a style

A `div` with no style is a row, not a block: two paragraphs in it are side by side. A `.moss` file that has no `page { }`
section brings a base with it, so that an element without a style is the same in a browser and in LilyFrame's native interface.
It applies to the whole page, not only to the styles of that file:

| Element | With the base |
| --- | --- |
| `div`, `ul`, `ol`, `li`, `hr`, `iframe` | `display: flex`, so a row |
| `p`, `h1` to `h6`, `span`, `a`, `img` | `display: block`; a `span` or an `a` inside a text is `inline` |
| all of these | no margin, padding, border or list marker, the text size and weight of their parent, `position: relative` |

The others (`main`, `section`, `button`) are as the browser has them. In a row, a child whose content is all `position: absolute` has
no width, and an empty `inline-block` stands at the top instead of on the text's line. For a page written as ordinary HTML:

- `display: block` in the style of that `div`: any style wins over the base;
- or a `page { }` section, for instance `page { body { margin: 0 } }`, **in every `.moss` file of the page**. The browser's own
  defaults are then back, with its font, its margins and its headings. One file without the section brings the base back for the
  whole page, whatever the order of the files, and `frog build` and `frog embed` warn of it (FLET1355).

### Live tokens

The optional `lilyframe.moss` library declares `--moss-tokens` for `frog build` and `frog embed`.
In `Examples/Froglet/moss-tokens`, run `frog install --offline` before using the option.
Check `frog help build` in the project for the installed option. A plain `.moss` stylesheet
still compiles without this library. The environment setting below applies only with the option.

A token is written into each rule as its value: `background: accent` gives `background:#e5484d`. With `--moss-tokens live`
(or `FROGLET_MOSS_TOKENS=live`) the rule reads the token's custom property, and setting that property on the root element
restyles the running page, whatever the values are used for:

```fletx
document.documentElement.style.setProperty("--lf-accent", "#2f9e44");
document.documentElement.style.removeProperty("--lf-accent");    // the value of the .moss file again
```

| In the `.moss` file | In the page |
| --- | --- |
| `tokens { accent: #e5484d; space: 8px }` | `:root{--lf-accent:#e5484d;--lf-space:8px;}` (`color.accent` is `--lf-color-accent`) |
| `edge: 1px solid line` in `tokens` | `--lf-edge:1px solid var(--lf-line);` |
| `padding: space (space * 2)` | `padding:var(--lf-space) calc(var(--lf-space) * 2)` |
| `color: rgba(red, 0, 0, 0.5)` | `color:rgba(var(--lf-red), 0, 0, 0.5)` |

Values are checked when the page is built, as without the option, and the page looks the same until a property is set. The
build names other classes: the pages of one build, their modules and their sheets go together.

**Themes.** `--lf-ink` set on the root is the token's value in every theme. To set one theme's alone, set `--lf-ink--dark` or
`--lf-ink--light`; they exist for the tokens that `tokens @dark` or `tokens @light` restates, and `--lf-ink` wins over them.
When only `@dark` restates a token, `--lf-ink--light` is its value outside the dark theme.

**What stays as built.** The build says each place that keeps a token's value, and why (FLET1354):

- a width in `breakpoints { }`, `ellipsis`, `max-width: auto`, and a token that holds `inherit`, `initial` or `unset`;
- a calculation in `fr`, or of a length divided by a length;
- a token that MOSS writes otherwise than CSS: an outline with its `offset`, a whole `animation` (its frames have another name
  in the page), a gradient's angle without a unit, `translate(pair)` where `pair` holds two lengths. The tokens it is made of
  are read: `outline: ring` with `ring: 2px solid accent offset 2px` follows `accent`;
- a calculation in `opacity`, `radius`, `outline`, `outline-offset`, `transition` and `animation`, and in the arguments of a
  gradient, `color-mix()`, `cubic-bezier()` and `steps()`, where LilyFrame reads no `calc()`. Give the place a token that holds
  the whole value: `r.big: 12px` and `radius: r.big` rather than `radius: r * 2`.

In a `@keyframes`, a token that a theme restates keeps its plain value under that theme, as without the option, and does not
follow `--lf-ink` there. LilyFrame reads the tokens of a `@keyframes` when an animation starts: one that is running keeps the
values it started with, and one that starts with the page has those of the sheet. `s.tokens()` gives the values of the build.

A value set from outside is not checked. One that CSS cannot use where the token is read gives that property its initial or
inherited value, so keep the kind of the token: `0px`, not `0`, for a length that a calculation reads.

Two sheets of a page that give a token of one name the same value share its property. When the values differ, the sheet included
last has `--lf-ink`, and the other's is named after its file, `--lf-ink--in-card` for `card.moss`. `mossPageOf` (Cli/PageWriter.flet)
lists a page's tokens with their properties, and whether a rule reads each.

A sheet with live tokens is up to a fifth longer (5 to 6 % once compressed, on the three largest of this repository), and lays
out in the same time. `Examples/Froglet/moss-tokens` is a page whose button changes a token.

MOSS itself is LilyFrame's `docs/moss.md`.

## Modules

`import parts.{Badge}` finds `parts.flet`, else `parts.fletx`; `name.web.fletx` and `name.native.fletx` replace
`name.fletx` for their target. An imported module may declare variables of its own (`var made = 0;`): they are set
before the entry runs, each module after those it imports, and are never exported. It still runs no statement of
its own (FLET1307).

## Variants by the device's form

`Item.mobile.fletx`, `Item.tablet.fletx` and `Item.desktop.fletx` beside `Item.fletx` replace the functions it
exports, by name, on a phone, a tablet or a desktop. The form is the page root's `data-form-factor`, read when the
function is called: one build runs on a phone and on a tablet. A variant keeps the contract: the same parameters
(names, types, which have a default) and the same result, or it does not compile (FLET1935); it exports nothing its
file does not. The modules that import `Item` are given the one that picks; inside `Item.fletx` itself the name
stays the file's own. Styles come first: a variant of a component is for a different layout of the same thing, not
for a size or a colour, which MOSS's `@mobile` blocks say.

The target is another axis, chosen when built: `name.web.fletx` and `name.native.fletx` (below).

## Limits

- No fragment yet (FLET1910).
- The `data-fx` marks stay on the elements; a hole that follows a state and has siblings keeps its
  `<template data-fx>` placeholder as its place.
- Natively each hole is one host call. The plan's single "clone this template and fill these holes" host call is not
  made: it needs a change of the host's ABI.
- `style={…}` property names are not checked against a registry.
- A state is not visible inside another function declared in the same block before it; a `for` statement's variable
  may take a state's name without a diagnostic.
- The editors do not know `.fletx` yet: the lexer gives tools every tag and template (`Lexer.Markup`).
- `frog check` takes `.flet` files only: its host has no `std.dom`. `frog build --target web` (or `--lib`) reports a
  `.fletx` file's errors.
