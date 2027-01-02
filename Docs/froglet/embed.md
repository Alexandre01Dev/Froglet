# A page or a script in an application of any language: `frog embed`

`frog embed hud.fletx` makes a page that a program written in C, C++, C#, Rust, Python, or in a game engine, can open,
fill, listen to and call. The author of the page writes nothing for it: what the page exports is what is given. A script
(`.flet`, no page) is embedded the same way, as one embeds Lua.

This page is for an author first ([what one writes](#what-an-author-writes), [the command](#the-command)), then for whoever
writes the application ([typed bindings](#typed-bindings)) or an adapter ([the description](#the-description), [the messages](#the-messages)). Two examples run as they are:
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
changed by the application changes everything made from it, tokens included (`edge: 1px solid color.accent`), as
[fletx.md](fletx.md) says of live tokens. A value that CSS cannot compute from a property (the width of an `@media`) keeps
the one it was built with: the command names each such place (FLET1354, a note), and a token with no other place is
`"live":false` in the description. With the optional `lilyframe.moss` library installed as a direct dependency, `--moss-tokens fixed` writes every value as it is built, and no token is then live.
A token that two sheets give different values has two names: `ink` is that of the sheet read last, `ink--in-look` that of
`look.moss`. One with a theme of its own (`tokens @dark`) can be set for this theme alone: `--lf-ink--dark`.

**A native library**, `extern "bag" fun bag_weight(swords: Int): Int;`, is called by a page or a script too. Bytecode cannot
call one, so the command builds such a program as a native library, with clang, without `--release` as well: one to three
seconds of processor at each save instead of a fifth of one, and a note says so (FLET1886). `libbag.dylib` (`.so`) is
looked for beside the page, else where `project.pad` says, as `frog build` does ([PACKAGES.md](../PACKAGES.md)). The program
loads it from that place, by its full path: an application installed on another machine needs a build made there, or the
library at the same path. A library that `project.pad` only names (`native sqlite3`) is looked for by its name when the program
runs. `frog build --lib` makes a library that leaves its project, and refuses one that is a file of it.

## The command

```text
frog embed <file.fletx | file.flet | folder> [-o <folder>] [--release] [--json]
           [--types <languages>] [--types-out <folder>] [--moss-tokens live|fixed]
           [--platform <name>] [--role <name>] [--variant <name>]
```

A folder stands for its `app.fletx`, else its `index.fletx`, else its only `.fletx`, else its `main.flet`. For `hud.fletx`
in a folder D, it writes:

| File | |
|---|---|
| `D/hud.html` | the page, whole: templates and the style sheets of the `.moss` files inside, and a link to each `.css` file beside it, for the fonts (`@font-face`) and the rules a `.moss` file has no words for. Its first line is `<!doctype html><!-- frog embed: hud.fletx -->`; a file of that name without this line is someone's, and is never written over (FLET1883). |
| `D/.lily/froglet/hud_embed.fletbc` | the program, as bytecode; none for one that calls a native library |
| `D/.lily/froglet/hud_embed.dylib` (`.so`, `.dll`) | with `--release`: the program as a native library, and `libhud_embed.dylib` beside it outside Windows. A build without `--release` removes it: an older library must not run with a newer page. |
| `D/.lily/embed/hud.json` | [the description](#the-description), written last |
| `D/.lily/embed/hud.built` | what the last run read, for the next one: frog's own |
| `D/.lily/.gitignore` | `*`, when there is none |

- **`-o <folder>`** writes the same there, with every other file of D (images, fonts, `.css`, `.js`, `.html`; not the
  Froglet and MOSS sources, `project.pad`, `frog.lock`, nor a name that starts with a dot): a folder to ship, with
  `--release`, that needs neither frog nor the sources.

**What runs the bytecode.** Without `--release` the program is a `.fletbc`, which the application's `lilyframe_embed` gives to
`libfletvm_dom` ([embed-machine.md](embed-machine.md)). A release of frog holds it in `fletvm`, beside `bin`, built from frog's own
commit; `frog doctor` says so on its line « edit and see ». A page is then seen again about half a second after it is saved. With a frog
that does not hold it, `lilyframe_embed` asks for `--release` at each save, which takes the seconds clang needs (`frog embed` itself
changes nothing to what it makes). A page that another version of frog made, and that this one cannot run, is refused when it opens,
with the command that makes it again.
- **`--json`** prints one line on the standard output, for a program that starts the command, and nothing else:
  `{"ok":true,"description":"/…/hud.json","diagnostics":[…]}` or `{"ok":false,"diagnostics":[…]}`. A diagnostic is
  `{"severity":"error","code":"FLET1202","message":"…","file":"/…/hud.fletx","line":12,"column":32,"endColumn":37,"help":"…","source":"…"}`;
  a severity is `error`, `warning` or `note`. Lines and columns start at 1 and are the author's own file's, never the
  bridge's. The exit code is 0 or 1.
- **Run it again after each save.** Nothing that it read changed: it looks at the files and stops. Files are written apart
  and moved into place, so that a program that reads them meanwhile finds the old one or the new one, never half of one;
  a program with an error leaves what the last run wrote.
- Several pages may share a folder: nothing is written that two of them would write.
- **`--platform`, `--role`, `--variant`** choose among the files and the declarations of a project whose `project.pad` has them,
  as for `frog build` ([platforms.md](platforms.md)).
- **What the program reaches.** Bytecode has no file, no network and no environment. A native library has what the `capability`
  lines of `project.pad` grant, its relative paths taken from the folder it is in, `.lily/froglet`, as for `frog build --lib`; a
  page of no project is held to nothing.
- **`--types csharp,rust,cpp,python`** writes [the program in the application's language](#typed-bindings), beside it or in
  `--types-out`.

## A kit for the application's language

A page needs an adapter in the application's language, and LilyFrame's two native libraries. `--for` puts them in place, with one small
example and nothing to compile of LilyFrame's:

```text
frog embed --for                                   the kits: name, language, size here, by whom
frog embed --for python [-o <folder>] [--offline]  in lilyframe-python, or the folder named, and the line that runs the example
frog embed ui/hud.fletx --for python               the same, then the page in its folder `page`, as with --release, and its typed bindings
frog embed --for acme.kotlin                       the kit of an extension installed before: frog extension install acme.frogpkg
```

- **What is there already stays**: a file of the same name that is another stops the command before it writes anything. `--force`
  replaces it. A second run changes nothing.
- **Where it comes from**: one `.zip` for each system, by https, kept in `~/.frog/cache/kits`. frog knows its size and its SHA-256
  beforehand and opens no other. `--offline` takes the one kept. `FROG_KITS=<folder>` takes the archives from a folder instead, and checks
  them the same way.
- **frog runs nothing of a kit**: it copies files, inside the folder named, never through a link. The line it shows is for you to run.
- **A page put in a kit** is made with `--release`: its program is a native library, which clang makes, since nothing in a kit runs
  bytecode. As with `-o`, the other files of the page's folder come with it, but for the kit's own.
- A Froglet program needs no kit: `frog add lilyframe.embed`.
- A system without a kit yet is said, with what to do instead.

**An extension gives kits** by data in its `frog-extension.json`:

```json
{ "format": 1, "id": "acme", "name": "Acme", "publisher": "Acme Ltd", "version": "1.0.0",
  "kits": [ { "name": "kotlin", "language": "Kotlin", "run": "kotlin counter.main.kts",
              "systems": { "macos-arm64": { "url": "https://example.com/acme-kotlin-1.0.zip", "folder": "acme-kotlin-1.0",
                                            "bytes": 4181220, "sha256": "…" } } } ] }
```

The archive holds one folder, `folder`, with a `README.md`; `types` may name bindings of `--types` that go with it. The kit is called
`acme.kotlin`: the names without a dot are LilyFrame's. A manifest that does not say all this is refused by `frog extension install`.

## Typed bindings

`frog embed hud.fletx --types rust` writes `hud.rs`: a type `Hud` that has what the page gives, under names and types
of Rust's. A value the page has no more, or a text where it takes an `Int`, is then an error of the application's
compiler (in Python, of the checker), not of a player's evening. The file is made from the description alone, and is
the only thing to add to an application that has LilyFrame's adapter for its language.

| `--types` | File | What it is |
|---|---|---|
| `csharp` | `Hud.cs` | `sealed class Hud` over a `LilyFrame.Embed.Page`, in a namespace of its own, `HudPage` (`RulesScript` for a script). C# 9 and netstandard2.0, without reflection: Unity takes it. |
| `rust` | `hud.rs` | `struct Hud` over a `lilyframe_embed::Page`: a module, `mod hud;` |
| `cpp` | `hud.hpp` | `class Hud` over a `lilyframe::Page`, C++17, beside `lilyframe.hpp`; the page's types are inside it: `Hud::Item` |
| `python` | `hud.py` | `class Hud(lilyframe.Page)`, annotated for a strict checker: a module, `from hud import Hud, Item` |

The page above, from each of them:

```python
hud = Hud.open("ui/hud.fletx")
hud.health = 73
hud.items = [Item("Sword", 1)]
hud.on_health(lambda health: print(health))     # the page changed it
now = hud.heal(10)
hud.use = lambda item: bag.use(item)            # what the page calls; None takes it back
hud.price = lambda item: 250
hud.style.color_accent = "#00ff00"
```

```rust
let hud = Hud::open("ui/hud.fletx", ViewOptions::default())?;
hud.set_health(73)?;
hud.set_items(&[Item { name: "Sword".into(), count: 1 }])?;
hud.on_health(|health| println!("{health}"));
let now = hud.heal(10)?;
hud.define_use(move |item| bag.borrow_mut().take(&item))?;
hud.define_price(|_| 250)?;                     // hud.page().undefine("price") takes it back
hud.style().color_accent("#00ff00")?;
```

```cpp
Hud hud = Hud::open("ui/hud.fletx");
hud.set_health(73);
hud.set_items({{"Sword", 1}});
hud.on_health([](std::int64_t health) { std::cout << health; });
std::int64_t now = hud.heal(10);
hud.define_use([&](const std::string &item) { bag.use(item); });
hud.define_price([](const std::string &) { return 250; });      // nullptr takes it back
hud.style().color_accent("#00ff00");
```

```csharp
using HudPage;

Hud hud = Hud.Open("ui/hud.fletx");
hud.Health = 73;
hud.Items = new[] { new Item("Sword", 1) };
hud.HealthChanged += health => Console.WriteLine(health);
long now = hud.Heal(10);
hud.Use = item => bag.Use(item);                // null takes it back
hud.Price = item => 250;
hud.Style.ColorAccent = "#00ff00";
```

**What the adapter has** stays at hand, for the page's turns, its picture and its events: `hud.page()`, `hud.Page` in
C#, `hud` itself in Python. A page made in another way is bound the same: `Hud::over(page)` in Rust, `Hud(page)` in
C++ (which keeps the page, or refers to one that outlives it), `new Hud(page)` in C#, `Hud(width, height)` then `show`
in Python. That is the way to give functions **before** the page runs, when it calls them as it first shows itself:
`hud = new Hud(new Page(options))`, `hud.Price = …`, then `hud.Page.Show("ui/hud.fletx")`.

**Names** take the case of the language: `maxHealth` is `max_health` in Rust, C++ and Python, `MaxHealth` in C#. One
that is a word of the language's, or that is taken already, by the adapter's class or by another name, is followed by
`_`: a value `text` is `text_` in Python, where every page has a function `text`; a parameter `fn` is `fn_` in Rust;
and beside `maxHealth`, `max_health` is `max_health_`. A name that starts with a digit has a `_` before it:
`2048.fletx` gives `_2048`. There is no other rule. The style `color.accent` is `color_accent`, `ColorAccent` in C#.

**Types.** `Int` is 64 bits everywhere, `Float` a double. A list, a map and a record are copies, both ways:
`hud.items` is read, changed, and set again. `T?` is `Option<T>`, `std::optional<T>`, `T?` and `T | None`; a record
that holds itself through a `T?` holds a `Box` in Rust and a `std::shared_ptr` in C++. An enum is one of the
language's. The `///` words of the program are those of the binding.

**Parameters that have a default** may be left out: from the last, in C++ and C#; from the last, by position or by
name, in Python; as `None` in Rust. `Some(None)` is there the `null` of a `T?`.

**A function that answers later**, `then: fun(List<Item>)`, is given its answer as the language has it: it returns a
`Task` in C#, a `concurrent.futures.Future` or the answer in Python; in Rust and C++ its last parameter is the answer,
to be given from any thread (`answer.send(items)`, `answer(items)`).

**The file is frog's**: do not edit it. It is written again when what the program gives changes, and left as it is
otherwise, date included, so that nothing is built twice. Its first line says what wrote it; a file of that name
without this line is someone's, and is never written over (FLET1883). Two pages of one name, in two folders, need two
`--types-out`.

**What it does not do.** Rust: a function that answers later has at most six parameters, and `Hud` holds a page that
this thread runs, not a `Page<Threaded>`. C#: a function of the application has at most sixteen. A function past these
is told in a comment of the file, and is given through the adapter.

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
 "styles":[{"name":"color.accent","property":"--lf-color-accent","value":"#e5484d","live":true}]}
```

- `kind` is `page` or `script`; a script has no `page` and no `styles`. Paths are from the folder that holds `.lily`.
- `native` holds the library of the system the command ran on, and is `{}` without `--release`. A program that calls a
  native library has it always, and no `bytecode`.
- `live` says whether a page that runs takes a new value of the token.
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
| `lf:throw` | `[7,"FLET2001","…","hud.fletx",12]` | the call failed: code, message, and the file, from the page's folder, and the line where the error was thrown; `""` and 0 when they are not known: an error of a library of Froglet's, or of the application, and any error of a native library |
| `lf:app` | `["use",["Sword"]]`, `["search",["sw"],3]` | calls a function of the application; with a number, it waits for `lf:answer` |
| `lf:fault` | `["set","health","an Int was expected, not \"x\""]` | a message was refused, and nothing changed: which, about what name, and why |

A wrong name, type or number of values is a `lf:fault`, or the `lf:throw` (FLET1884) of its call; it never stops the
program. The place of what is wrong comes first: `[2].count: an Int was expected, not "x"`. `73.0` is an `Int`; `1.5`,
and what 64 bits do not hold, are not. Lists and objects nested more than 200 deep are refused.

**A function that answers at once** (`extern "app" fun price(item: String): Int`) asks its host, in a page as in a script,
for an attribute of the document's root element (std.dom's operation 47, `getAttribute`), named `lf:app ` followed by
`["price",["Sword"]]`. The answer is `=250` (JSON after `=`), or `!why` for a failure. A null answer, and a refusal, say that
the application does not give the function. The host must answer without calling the program back.

`console.log` and `print` go to the host's console (operation 150; 151 for `console.error`). What a file's top level prints
comes before the host is there: it goes to the output of the process.

**A call without end.** In bytecode, a function that calls itself without end fails its call (`lf:throw`, FLET5003), and
the program takes the next one; `FLETVM_STEPS` and `FLETVM_MEMORY` bound a loop and what it keeps
([embed-machine.md](embed-machine.md)). A native library has no such guard: it takes the stack of the thread until the
process falls. Run what you did not write as bytecode.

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
| FLET1886 | a note: the program calls a native library, so it is built as one |

`frog explain FLET1881` says more of each.

## Tests

`Tools/FrogCliSelfHost/tests/Embed.sh <frog> <work folder> [libfletvm_dom]` (the command and the messages), `EmbedEdges.sh`, with the
same arguments (pages of every kind, an application that sends anything, files saved at bad times, native libraries), and
`EmbedTypes.sh <frog> <work folder> [bindings]` (the four languages). `EmbedKits.sh <frog> <work folder>`: the kits, hostile archives and
manifests among them. frog's list of LilyFrame's kits is written by `Tools/FrogCliSelfHost/own-kits.sh <frog-extension.json>`, from the
manifest that LilyFrame's `bindings/kits/build.sh` makes.
