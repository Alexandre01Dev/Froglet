# std.dom: a page's script in Froglet

A page's Froglet logic is a script beside a plain HTML and CSS page, as JavaScript is. It finds elements, changes
their text, classes and attributes, clones `<template>`s and listens to events with function values, under the web's
names. The same `logic.flet` builds for a browser (`frog build --target web`, [web.md](web.md)) and for LilyFrame's
native host (`frog build --lib`, [c-abi.md](c-abi.md), ABI 2). The page never holds markup in strings: its structure is
its HTML file, its look its CSS, and the script only moves, fills and clones what the page already holds.

```html
<ul id="list"></ul>
<button id="add" type="button">Add</button>
<template id="item"><li class="item"><span class="label"></span><button class="remove">x</button></li></template>
<script type="application/froglet" src="logic.flet"></script>
```

```froglet
include std.dom;

export fun start() {
    document.getElementById("add").addEventListener("click", fun(e: Event) {
        const row = document.getElementById("item").content.cloneNode(true);
        row.querySelector(".label").textContent = "New item";
        row.querySelector(".remove").addEventListener("click", fun(e: Event) {
            e.currentTarget.closest("li").remove();
        });
        document.getElementById("list").append(row);
    });
}
```

A page script exports `start()` (no result); the host calls it once the page is loaded. Everything else happens in
listeners, timers and message listeners the script registers. A logic that does not include std.dom keeps the older
contract (`start`, `handle`, `timer`, `message` returning effect text, LilyFrame's docs/froglet-page-logic.md), which
both hosts still run.

The complete table of members, with the host operation each one is natively and the JavaScript it is on the web, is
`Froglet/StandardLibrary/Dom/DomApi.cs`; the C backend generates its C from it (`FletCDom.cs`), the web build its
JavaScript (`Froglet.Js/Web/JsPageNatives.cs`).

## The API

Globals: `document` (Document), `window` (Window), `console` (Console), `history` (History), `location` (Location).

Functions: `setTimeout(callback: fun(), ms: Int): Int`, `setInterval(callback, ms): Int`, `clearTimeout(id)`,
`clearInterval(id)`, `send(channel: String, payload: String)` (to the host: an unbound-electron app's main process, or
the standard output), `onMessage(listener: fun(channel: String, payload: String))` (the host's messages).

| Type | Members |
|---|---|
| Document | `getElementById`, `querySelector`, `querySelectorAll` (List<Element>), `createElement`, `createTextNode(data): Text`, `createDocumentFragment(): DocumentFragment`, `body`, `documentElement`, `title` (read and write), `activeElement`, `addEventListener`, `removeEventListener` |
| Element | `textContent`, `id`, `className`, `tagName`, `getAttribute` (String?), `setAttribute`, `removeAttribute`, `hasAttribute`, `toggleAttribute(name, force?)`, `classList`, `style`, `dataset`, `append(node or String)`, `appendChild`, `prepend(node or String)`, `remove`, `replaceChildren()`, `insertBefore(node, child?)`, `replaceWith`, `before`, `after`, `querySelector`, `querySelectorAll`, `closest`, `matches`, `parentElement`, `children`, `firstElementChild`, `lastElementChild`, `nextElementSibling`, `previousElementSibling`, `childElementCount`, `cloneNode(deep)`, `content` (a template's, a DocumentFragment), `value`, `checked`, `disabled`, `hidden`, `focus`, `blur`, `scrollIntoView`, `scrollTop`, `scrollLeft`, `clientWidth`, `clientHeight`, `offsetLeft`, `offsetTop`, `offsetWidth`, `offsetHeight`, `getBoundingClientRect()` (DOMRect), `addEventListener`, `removeEventListener` |
| Text | `data` (read and write), `textContent`, `remove()`, `parentElement` |
| DocumentFragment | `append(node or String)`, `prepend(node or String)`, `replaceChildren()`, `querySelector`, `querySelectorAll`, `children`, `firstElementChild`, `lastElementChild`, `childElementCount`, `textContent`, `cloneNode(deep)` |
| DOMStringMap | `get(name): String?`, `set(name, value)`, `delete(name)`, `has(name)`: `dataset.set("rowId", "7")` is `data-row-id="7"`; a name with a hyphen before a lower-case letter is refused (FLET3305), as the web refuses it |
| DOMRect | `left`, `top`, `x`, `y`, `width`, `height`, `right`, `bottom` (Int, CSS pixels rounded as `clientX` is): the element's border box as drawn, its transforms applied, in the viewport. The web keeps the box `getBoundingClientRect()` saw; the native host reads the box again at each member, so read it in the listener that needs it. 0 where nothing is laid out |
| DOMTokenList | `add`, `remove`, `toggle(token, force?)`, `contains`, `replace` |
| CSSStyleDeclaration | `setProperty`, `removeProperty`, `getPropertyValue` |
| Event | `type`, `target`, `currentTarget`, `key`, `code`, `shiftKey`, `ctrlKey`, `altKey`, `metaKey`, `clientX`, `clientY`, `button`, `deltaX`, `deltaY`, `data`, `detail`, `repeat`, `state` (popstate), `oldURL`, `newURL` (hashchange), `preventDefault()`, `stopPropagation()` |
| Window | `innerWidth`, `innerHeight`, `addEventListener`, `removeEventListener` (`"popstate"` when the history moves, `"hashchange"` when its fragment does) |
| History | `pushState(state: String, url: String)`, `replaceState(state, url)`, `back()`, `length`, `state` (String?) |
| Location | `pathname`, `search`, `hash`, `href` (Strings, as the web gives them: `search` and `hash` keep their `?` and `#`); `hash` is also set |
| Console | `log(value)`, `error(value)` (a value is shown as `str` shows it) |

Element, Text and DocumentFragment are Nodes: `appendChild`, `insertBefore`, `replaceWith`, `before` and `after` take
any of them, `append` and `prepend` also take a String (a text node made from it, never parsed as markup).
`template.content` is a DocumentFragment: `content.cloneNode(true)` is one too, and appending it moves its children.

The session history gives a page addresses without loading anything: `history.pushState(state, "/parametres")` adds a
step, `replaceState` rewrites the current one, and the browser's Back (or `history.back()`) moves to the step before and
fires `popstate` on `window`; the event's `state` is the String that step was pushed with, null for the page's first
step. A window stack opens a step per window and closes the top one on `popstate`: Back closes what is on top, as
people expect of a dialog in a web app. On a server render, `location` reads the request's address
(`FletServerPage.Address`) and `pushState` moves it; `back` does nothing. LilyFrame's native host keeps a history
too: a page's first address is `app://local/` with the page's file name, query and fragment as the host opened it
(FrogLight's `--page index.html#view=noeuds`: `location.hash` is `#view=noeuds` from `start()`), popstate comes at the
host's next pump (as a browser's, in a later task), and Alt+←, the keyboard's Back key, the mouse's Back button and the
host's own Back (a phone's gesture) go back when the page does not take them. A native host without a history refuses
these calls (FLET3305).

The fragment moves as a browser moves it: `location.hash = "view=carte"` (one leading `#` dropped), a click on a link
to a fragment of the page's address (`<a href="#view=carte">`, not cancelled) and Back onto a step that differs only by
its fragment fire `popstate` (null state for a fragment's step), then `hashchange` on `window`, whose `oldURL` and
`newURL` are the whole addresses before and after. The same fragment set again is no navigation; a link to the address
already shown replaces its step (popstate, no hashchange); `pushState` and `replaceState` never fire either. Natively
both events come at the next pump, after what the call that moved the address does; on the web popstate comes at once,
so a page that logs after `location.hash = …` in the same listener sees the order differ.

A member of a nullable receiver (`document.getElementById("x").textContent`) is accepted, as JavaScript accepts it,
and fails at run time with FLET3304 when the receiver is null. A listener is a function value; `removeEventListener`
removes what `addEventListener` added with the same function value (a lambda kept in a `const`). A failure inside a
listener is reported on the console and does not stop the page, as a browser reports a listener's exception.

std.json (`include std.json as json;`) reads the JSON a message carries: `json.parse(text): Json` (or `json.tryParse(text): Json?`, null when the text is not JSON), then `get(name)`,
`has(name)`, `at(index)`, `keys()`, `items()`, `length`, `text`, `int`, `bool`, the `isNull`/`isObject`/`isArray`/
`isString`/`isNumber` tests, and `json.quote(text)` to write a String as JSON. See [json.md](json.md).

## Filling from data: bind and list

The page's HTML says where a value goes; the script hands the value over.

```html
<template id="row">
  <li><span data-text="name"></span> <a data-attr-href="link" data-show="link">site</a>
      <em data-class-late="late" data-text="due.day"></em></li>
</template>
<ul id="rows"></ul>
```

```froglet
include std.dom;

record Due { day: String }
record Row { id: Int, name: String, link: String?, late: Bool, due: Due }

fun draw(rows: List<Row>) {
    const template = document.getElementById("row");
    list(document.getElementById("rows"), rows, fun(r: Row): String { return str(r.id); }, fun(r: Row): Element {
        const li = template.content.cloneNode(true).firstElementChild;
        bind(li, r);
        return li;
    });
}
```

`bind(element, value)` fills `element` and the elements under it from `value`: a record declared in the same file, or a
`Json` (json.parse's). Each binding attribute names a member, or a dotted path through records and
objects (`due.day`); a missing member is null.

| Attribute | Effect |
|---|---|
| `data-text="path"` | `textContent` set to the value shown as text |
| `data-show="path"` | `hidden` removed when the value is there, set when it is null, missing or false |
| `data-attr-<name>="path"` | the attribute `<name>` set to the value shown as text (`""` for true), removed when the value is null, missing or false |
| `data-class-<name>="path"` | the class `<name>` on when the value is there and not false, off otherwise |

- Shown as text: a String as it is, a number as its JSON text (a Float's NaN and infinities are null), `true`/`false`, `""` for null, a list, record
  or map as compact JSON (JSON.stringify's quoting, the members in the record's order).
- Order: the element first, then its element children depth first, each element's attributes by name (UTF-16 order),
  each read when its turn comes, so a `data-attr-data-text` changes the path a later `data-text` reads.
- bind stops at an element that carries `data-key` (a `list` item: its own render binds it) and does not go into a
  template's content; a template's text does not count in its ancestors' `textContent` there.
- Only what differs is written: a text, an attribute, a class that already holds the value is left as it is.
- Every write goes through the checks below: `data-attr-onclick` or `data-attr-href` given a `javascript:` URL fails
  with FLET3305, as `setAttribute` does, and a `data-text` on a `title`, `script` or `style` with another text fails as
  `textContent` does. The writes before the failure stay.
- The value is written once as JSON by code the compiler generates for its type, and the host fills the tree in one
  call (native operation 170, the web build's `$fg`).

`list(parent, items, key, render)` keeps `parent`'s children in step with `items` (a list of a record of the file,
`Json`, `String` or `Int`): `key(item)` names each item (two items with one key fail with FLET3305) and `render(item)`
makes its element, which `list` marks with `data-key`.

- A new key is rendered and put in place; a key gone has its element removed.
- A kept key keeps its element, unless the item changed (its `str` differs from the last call's): then it is rendered
  again and the new element replaces the old one.
- Elements move only as needed: the longest run of kept items already in order stays, the others are moved before
  their next sibling.
- `parent` belongs to the list: its other children are not touched, but the list's own are placed by it alone. Its
  state (keys, elements, the items' `str`) is the script's, keyed by `parent`.

`bind` and `list` are written as functions in std.dom; the compiler turns each call into a call of code written for the
value's type (`__db_<Type>`, `__dl_<Type>`), appended to the module, for the VM, the C backend and the web alike. With
`include std.dom as dom;` they are `dom.bind` and `dom.list` (under an alias std.dom's globals, `document` among
them, are not reached yet: a page script includes std.dom bare). The value's type must be known where the call is made:
a record declared in the same file or `Json` for `bind`, and also `String` or `Int` items for `list` (FLET3306
otherwise).

## The checks (both hosts)

The page's checks are the same on the web and natively (froglet-lib.js chunk `fl`; LilyFrame's
`native/lilyframe-host/src/froglet/dom.rs`), refused with FLET3305:

- an attribute named `on…` or `srcdoc`, or a name that is not `[A-Za-z_:][-A-Za-z0-9_:.]*`;
- in a URL attribute (`href`, `src`, `srcset`, `action`, `formaction`, `poster`, `data`, `xlink:href`… by local
  name), a `javascript:` or `vbscript:` URL or a `data:` URL other than a raster image's, read as the URL parser reads
  it (spaces and controls removed, any case; each candidate of a `srcset`);
- in a style (the `style` attribute or `setProperty`'s value), a script URL, `expression(`, `-moz-binding` or
  `behavior:`; a property name that is not a CSS identifier or custom property;
- creating, or putting in the page (itself or anywhere in its subtree), a `script`, `iframe`, `frame`, `frameset`,
  `object`, `embed`, `applet`, `portal`, `fencedframe`, `base`, `meta`, `link`, `noscript`, `style`, `title`, or SVG's
  `set`, `animate`, `animateMotion`, `animateTransform`, `discard`, `handler`, `listener`;
- children or text for a `script`, `style`, `iframe`, `frame`, `frameset`, `object`, `embed`, `applet`, `noscript` or
  `title` (the window's title is `document.title`).

Bounds: 4,096 timers (FLET3306), and natively 500,000 nodes, trees 512 deep (200 for one insertion into the page),
262,144 listeners, 16 MiB of text a call, 64 MiB of page changes a turn, and 20 million steps of work (nodes visited,
selector steps) for one call into the logic (FLET3306).

## Natively: the host table (ABI 2)

A library whose logic includes std.dom exports three more functions (c-abi.md, "Pages"):

```c
logic_status logic_dom_attach(logic_runtime *runtime, FrogletDomHostFn host, void *context);
logic_status logic_dom_dispatch(logic_runtime *runtime, int64_t listener, int64_t event);
logic_status logic_dom_message(logic_runtime *runtime, int64_t listener, const char *channel, size_t channel_length,
                               const char *payload, size_t payload_length);
```

Each page call is one call of the host's function, `host(context, &call, &result)`:

- `op`: the operation (DomApi.cs's `Op`); `node`: the receiver's handle (an element's, `document`'s, an event's);
- `text`, `text2`: the String arguments, UTF-8, in order;
- `other`, then `number`: the node, listener and Int arguments in order; a Bool is always in `number` (0, 1, or -1
  when an optional one is left out);
- the host answers `status` 0 (else 1 refused, FLET3305; 2 no such node, FLET3304; 3 a bound, FLET3306, with the
  reason in `text`) and `value` (an Int, a Bool, a node's handle, 0 for null), `text` (with `has_text`; the host's until
  its next answer) or `nodes` (a list of elements).

Listeners and callbacks are numbered in a table on the library's side: the host is handed the number (`other` of
`addEventListener`, `setTimeout`, `onMessage`) and calls `<lib>_dom_dispatch(rt, listener, event)` with the handle of
the event it keeps (0 for a timer), or `<lib>_dom_message` for a message. Handles are the host's: the library never
reads a node, and the host checks every handle it is given.

## Not yet

- Text typed in a field: the native host gives `beforeinput` (cancel it to keep the field from typing) and `change`
  with the value, not `input` at each key.
- Selectors natively: `*`, types, `#id`, `.class`, attribute tests (`=`, `~=`, `|=`, `^=`, `$=`, `*=`, ` i`),
  `:first-child`, `:last-child`, `:only-child`, `:empty`, `:checked`, `:disabled`, `:enabled`, `:not()` of compounds,
  the four combinators and lists; others are refused (FLET3305) where a browser matches them.
- Components (`.fletx`) are a later step.
