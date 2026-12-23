# A page or a script in an application of any language: `frog embed`

`frog embed hud.fletx` makes a page that a program written in C, C++, C#, Rust, Python, or in a game engine, can open,
fill, listen to and call. The author of the page writes nothing for it: what the page exports is what is given. A script
(`.flet`, no page) is embedded the same way, as one embeds Lua.

This page is for an author first ([what one writes](#what-an-author-writes), [the command](#the-command)), then for whoever
writes an adapter ([the description](#the-description), [the messages](#the-messages)). Two examples run as they are:
`Examples/Froglet/embed/hud` (a health bar and a bag) and `Examples/Froglet/embed/rules` (the rules of a fight).

## What an author writes

```froglet
// hud.fletx
include std.dom;
include "hud.moss" as s;

export record Item { name: String, count: Int }

store {
    /// The player's health, from 0 to 100.
    health: Int = 100
    items: List<Item> = []
}

extern "app" fun use(item: String);                              // the application does something
extern "app" fun price(item: String): Int;                       // it answers at once
extern "app" fun search(text: String, then: fun(List<Item>));    // it answers when it can

export fun heal(amount: Int): Int { setHealth(health() + amount); return health(); }

export fun App(): Node {
    return <main class={s.hud}>
        <p>Health: {health()}</p>
        <ul>{for (it in items()) key(it.name) <li onClick={fun(e: Event) { use(it.name); }}>{it.name}</li>}</ul>
    </main>;
}
```

| What the application gets | From |
|---|---|
| a **value** it reads, writes and hears of | each `store` value of the entry file (`store { }`, or `store var` in a `.flet` file) |
| a **function** it calls | each `export fun` of the entry file, but `App`, the components (they return a `Node`) and `start` |
| a **function it gives** | each `extern "app" fun` of the entry file and of the project's files it includes |
| a **style** it changes | each token of the MOSS sheets included (`color.accent`) |

**What crosses** is a copy: `Bool`, `Int`, `Float`, `String`, `T?`, `List<T>`, `Map<String, T>`, and the records and enums
declared in the entry file or exported by a file of the project, nested freely. An enum whose choices carry a value does
not, nor a class, a function, or a `type Score = Int` (write `Int`). A value or a function of another type is left out, and
the command says so (FLET1882, a note): the program runs as it is. A function that is generic, `async`, or declared twice
under one name is left out too. In an `extern "app"`, a type that does not cross is an error (FLET1881), in `frog check`
already.

**`extern "app"`** is no native code: it needs no `ffi` capability and works in a page. Only its last parameter may be a
function; it is given the answer, one value, and `: Void` may be left out of its type. A function that answers at once can
fail, and the failure is an `Error` (FLET1885) at the call, which the program may catch; so is a page opened where there is
no application, in a browser: a component that calls one outside a `try` is not shown there. A failed answer that was to
come later is written in the console. `frog build`, `frog run` and `frog test` refuse a program that has one (FLET1880):
there, no application is there to give it. Call it from a function, a listener or `App`: a file's top level runs before
the application is reachable.

**A page** needs `export fun App(): Node`, whose parameters all have a default. A page that has a `start` of its own shows
itself: `frog embed` calls that `start` and puts nothing in the document. **A script** may have a `start`, called once.

**`store var`** in a script is watched by comparison: its changes are told after each message, before the answer to a
call, and every tenth of a second in a program that uses timers. The `store { }` of a page is told as it changes.

**Styles.** The page is written with its tokens as CSS properties (`color: var(--lf-color-accent)`), so that a token
changed by the application changes everything made from it, tokens included (`edge: 1px solid color.accent`). A token used
where CSS takes no property (the width of an `@media`) keeps the value it was built with.

## The command

```text
frog embed <file.fletx | file.flet | folder> [-o <folder>] [--release] [--json]
           [--types <languages>] [--types-out <folder>]
```

A folder stands for its `app.fletx`, else its `index.fletx`, else its only `.fletx`, else its `main.flet`. For `hud.fletx`
in a folder D, it writes:

| File | |
|---|---|
| `D/hud.html` | the page, whole: templates and style sheets inside. Its first line is `<!doctype html><!-- frog embed: hud.fletx -->`; a file of that name without this line is someone's, and is never written over (FLET1883). |
| `D/.lily/froglet/hud_embed.fletbc` | the program, as bytecode |
| `D/.lily/froglet/hud_embed.dylib` (`.so`, `.dll`) | with `--release`: the program as a native library, and `libhud_embed.dylib` beside it outside Windows. A build without `--release` removes it: an older library must not run with a newer page. |
| `D/.lily/embed/hud.json` | [the description](#the-description), written last |
| `D/.lily/embed/hud.built` | what the last run read, for the next one: frog's own |
| `D/.lily/.gitignore` | `*`, when there is none |

- **`-o <folder>`** writes the same there, with every other file of D (images, fonts, `.css`, `.js`, `.html`; not the
  Froglet and MOSS sources, `project.pad`, `frog.lock`, nor a name that starts with a dot): a folder to ship, with
  `--release`, that needs neither frog nor the sources.
- **`--json`** prints one line on the standard output, for a program that starts the command, and nothing else:
  `{"ok":true,"description":"/…/hud.json","diagnostics":[…]}` or `{"ok":false,"diagnostics":[…]}`. A diagnostic is
  `{"severity":"error","code":"FLET1202","message":"…","file":"/…/hud.fletx","line":12,"column":32,"endColumn":37,"help":"…","source":"…"}`;
  a severity is `error`, `warning` or `note`. Lines and columns start at 1 and are the author's own file's, never the
  bridge's. The exit code is 0 or 1.
- **Run it again after each save.** Nothing that it read changed: it looks at the files and stops. Files are written apart
  and moved into place, so that a program that reads them meanwhile finds the old one or the new one, never half of one;
  a program with an error leaves what the last run wrote.
- Several pages may share a folder: nothing is written that two of them would write.

## The description

`.lily/embed/hud.json`, for the page above:

```json
{"format":1,"kind":"page","name":"hud","prefix":"hud_embed","page":"hud.html",
 "bytecode":".lily/froglet/hud_embed.fletbc","native":{"macos-arm64":".lily/froglet/hud_embed.dylib"},
 "frog":"0.1.0-selfhost",
 "sources":[{"path":"hud.fletx","size":812,"modified":1766505600123},{"path":"hud.moss","size":240,"modified":1766505600123}],
 "values":[{"name":"health","type":"Int","doc":"The player's health, from 0 to 100."},{"name":"items","type":"List<Item>","doc":""}],
 "functions":[{"name":"heal","parameters":[{"name":"amount","type":"Int"}],"returns":"Int","doc":""}],
 "application":[{"name":"use","parameters":[{"name":"item","type":"String"}],"returns":"Void","answers":null,"doc":""},
                {"name":"price","parameters":[{"name":"item","type":"String"}],"returns":"Int","answers":null,"doc":""},
                {"name":"search","parameters":[{"name":"text","type":"String"}],"returns":"Void","answers":"List<Item>","doc":""}],
 "types":[{"name":"Item","record":[{"name":"name","type":"String"},{"name":"count","type":"Int"}]},
          {"name":"Rank","enum":["low","high"]}],
 "styles":[{"name":"color.accent","property":"--lf-color-accent","value":"#e5484d"}]}
```

- `kind` is `page` or `script`; a script has no `page` and no `styles`. Paths are from the folder that holds `.lily`.
- `native` holds the library of the system the command ran on, and is `{}` without `--release`.
- `sources` are the files a rebuild depends on, from the program's own folder (`../shared/x.moss` is possible), with their
  size and the time they were written, in milliseconds since 1970: when one differs, run the command again. `modified` is 0
  for a file saved while the command ran.
- A type is written as Froglet writes it, with no space but after the comma of a `Map`: `Int`, `Int?`, `List<Item>`,
  `Map<String, Int>`. `doc` is the `///` comment, its lines joined by a line break, else `""`.
- A parameter that a call may leave out, with those after it, has `"optional":true`.
- `returns` is `Void` for a function that gives nothing. In `application`, `answers` is the type of an answer that comes
  later, else null.

## The messages

The page's host is [std.dom's](c-abi.md#pages-abi-2): the program calls `send(channel, payload)`, and hears `onMessage`.
Every channel here starts with `lf:`, so that the author's own keep working beside them. A payload is JSON; a record is an
object, an enum the name of its choice, an absent `T?` null (left out of an object, it is null too). An `Int` is written
with all its digits: read 64 bits, not a double.

**To the program:**

| Channel | Payload | |
|---|---|---|
| `lf:set` | `["health",73]` | sets a value |
| `lf:call` | `[7,"heal",[10]]` | calls a function; 7 is the application's number for this call. Last parameters that have a default may be left out. |
| `lf:answer` | `[3,250]`, `[3,null,"why"]` | the answer to question 3, or why there is none |
| `lf:style` | `["--lf-color-accent","#0f0"]` | sets a CSS property of the document, `""` takes it away. A name in `--lf-` must be a token's. |
| `lf:get` | `[8,"health"]` | answered by `lf:return` |

**From the program:**

| Channel | Payload | |
|---|---|---|
| `lf:ready` | `{"values":{"health":100,"items":[]}}` | once, when the program has started |
| `lf:value` | `["health",83]` | the program changed the value. Not sent for what `lf:set` just stored; the last one only, when a turn changes a value several times; before the `lf:return` of the call that changed it. |
| `lf:return` | `[7,83]` | what the function gave (null: nothing) |
| `lf:throw` | `[7,"FLET2001","…","hud.fletx",12]` | the call failed: code, message, and the file and the line when they are known, else `""` and 0 |
| `lf:app` | `["use",["Sword"]]`, `["search",["sw"],3]` | calls a function of the application; with a number, it waits for `lf:answer` |
| `lf:fault` | `["set","health","an Int was expected, not \"x\""]` | a message was refused, and nothing changed: which, about what name, and why |

A wrong name, type or number of values is a `lf:fault`, or the `lf:throw` (FLET1884) of its call; it never stops the
program. The place of what is wrong comes first: `[2].count: an Int was expected, not "x"`. `73.0` is an `Int`; `1.5`,
and what 64 bits do not hold, are not. Lists and objects nested more than 200 deep are refused.

**A function that answers at once** (`extern "app" fun price(item: String): Int`) asks its host, in a page as in a script,
for an attribute of the document's root element (std.dom's operation 47, `getAttribute`), named `lf:app ` followed by
`["price",["Sword"]]`. The answer is `=250` (JSON after `=`), or `!why` for a failure. A null answer, and a refusal, say that
the application does not give the function. The host must answer without calling the program back.

`console.log` goes to the host's console (operation 150; 151 for `console.error`), `print` to the standard output of the
process.

**What an adapter does**, then: read the description, open the page or the program, wait for `lf:ready`, keep the last value
of each name from `lf:ready` and `lf:value` so that reading one waits for nothing, pair `lf:return` and `lf:throw` with its
calls, and answer `lf:app`. A value set by the application and changed by the program at the same moment crosses on the way:
the program's `lf:value` is then the last word.

## The codes

| Code | What |
|---|---|
| FLET1880 | an `extern "app"` function in a program built without `frog embed` |
| FLET1881 | an `extern "app"` function whose types cannot cross |
| FLET1882 | a note: a value or a function that is not given to the application, and why |
| FLET1883 | `frog embed` cannot make this program |
| FLET1884 | at run time: the application sent what the program does not take |
| FLET1885 | at run time: a function of the application failed, or is not there |

`frog explain FLET1881` says more of each.
