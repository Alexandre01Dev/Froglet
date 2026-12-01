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

Globals: `document` (Document), `window` (Window), `console` (Console).

Functions: `setTimeout(callback: fun(), ms: Int): Int`, `setInterval(callback, ms): Int`, `clearTimeout(id)`,
`clearInterval(id)`, `send(channel: String, payload: String)` (to the host: an unbound-electron app's main process, or
the standard output), `onMessage(listener: fun(channel: String, payload: String))` (the host's messages).

| Type | Members |
|---|---|
| Document | `getElementById`, `querySelector`, `querySelectorAll` (List<Element>), `createElement`, `body`, `documentElement`, `title` (read and write), `activeElement`, `addEventListener`, `removeEventListener` |
| Element | `textContent`, `id`, `className`, `tagName`, `getAttribute` (String?), `setAttribute`, `removeAttribute`, `hasAttribute`, `toggleAttribute(name, force?)`, `classList`, `style`, `append`, `appendChild`, `prepend`, `remove`, `replaceChildren()`, `insertBefore(node, child?)`, `replaceWith`, `before`, `after`, `querySelector`, `querySelectorAll`, `closest`, `matches`, `parentElement`, `children`, `firstElementChild`, `lastElementChild`, `nextElementSibling`, `previousElementSibling`, `childElementCount`, `cloneNode(deep)`, `content` (a template's), `value`, `checked`, `disabled`, `hidden`, `focus`, `blur`, `scrollIntoView`, `scrollTop`, `scrollLeft`, `clientWidth`, `clientHeight`, `offsetLeft`, `offsetTop`, `offsetWidth`, `offsetHeight`, `addEventListener`, `removeEventListener` |
| DOMTokenList | `add`, `remove`, `toggle(token, force?)`, `contains`, `replace` |
| CSSStyleDeclaration | `setProperty`, `removeProperty`, `getPropertyValue` |
| Event | `type`, `target`, `currentTarget`, `key`, `code`, `shiftKey`, `ctrlKey`, `altKey`, `metaKey`, `clientX`, `clientY`, `button`, `deltaX`, `deltaY`, `data`, `detail`, `repeat`, `preventDefault()`, `stopPropagation()` |
| Window | `innerWidth`, `innerHeight`, `addEventListener`, `removeEventListener` |
| Console | `log(value)`, `error(value)` (a value is shown as `str` shows it) |

A member of a nullable receiver (`document.getElementById("x").textContent`) is accepted, as JavaScript accepts it,
and fails at run time with FLET3304 when the receiver is null. A listener is a function value; `removeEventListener`
removes what `addEventListener` added with the same function value (a lambda kept in a `const`). A failure inside a
listener is reported on the console and does not stop the page, as a browser reports a listener's exception.

std.json (`include std.json as json;`) reads the JSON a message carries: `json.parse(text): Json`, then `get(name)`,
`has(name)`, `at(index)`, `keys()`, `items()`, `length`, `text`, `int`, `bool`, the `isNull`/`isObject`/`isArray`/
`isString`/`isNumber` tests, and `json.quote(text)` to write a String as JSON. See [json.md](json.md).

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
