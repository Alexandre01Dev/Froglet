# A shared list: the page and its server in one project

Several people open the same list, for a party. Each can add an item, check it or remove it, and the others see it
a moment later. The list survives a restart of the server.

| File | What it is |
|---|---|
| `src/list.flet` | the records and the rules. The page and the server import this same file |
| `src/keeper.flet` | the server's functions: `changes`, `add`, `tick`, `remove`. They know nothing of HTTP |
| `src/shelf.flet`, `src/fileshelf.flet` | where the list is kept: a contract, `Shelf`, with a maker in memory and one in a file |
| `src/app.fletx`, `src/app.moss` | the page |
| `src/party.flet`, `src/party.web.flet` | the server's functions as the page calls them: directly, or by HTTP in a browser |
| `src/routes.flet`, `src/main.flet` | from a request to a function, and the server itself (`std.http`) |
| `desktop/desktop.fletx` | the page in a window of the computer |

The server needs a frog of 24 December 2026 or later (commit d6852faeb): `std.http` stops at once in the native programs
of an older one. It was tried with the frog of 5117872db.

```bash
frog test tests
```

The tests call the rules and the server's answers without a page and without a network.

## Three ways to deliver it

The sources are the same in the three. What changes is an address, or the file that holds the calls.

**Together.** One native program gives the page and answers its calls.

```bash
frog build --target web src -o out
frog build --native --release src/main.flet -o shared-list
./shared-list                                      # http://localhost:8830/  (#Mint or #Moss: open it as somebody else)
```

The program looks for `out` and `data` in the folder of the project where it was built, even when it is started from another
one. Moved to a machine without that folder, it stops: `FLET3005: Folder cannot be listed.`

**Apart.** The page is a folder of files on any host. It calls the server by its address, and the server lets that page
alone read its answers.

```bash
cp -R out page
sed -i '' 's#data-server=""#data-server="http://localhost:8832"#' page/index.html
python3 -m http.server 8831 --bind 127.0.0.1 -d page &
SHARED_LIST_PORT=8832 SHARED_LIST_PAGE=none SHARED_LIST_ALLOW=http://localhost:8831 ./shared-list
```

**Without a network.** The page is a native library in FrogLight, and the server's functions are in the same library:
`party.flet` calls them directly. The list is in memory there.

```bash
mkdir -p app && cat > app/desktop.html <<'HTML'
<!doctype html>
<html lang="en">
<head><meta charset="utf-8"><title>For the party</title><link rel="stylesheet" href="app.css"></head>
<body><script type="application/froglet" src="desktop.fletx"></script></body>
</html>
HTML
frog build --lib desktop/desktop.fletx --shared --name desktop -o app/.lily/froglet --page app/desktop.html
froglight --site app --page desktop.html --app --grant froglet-native
```

Three things are missing there, and the page is written so that it needs none of them.

- In a page's library, what follows an `await` never runs (frog of 5117872db), so the calls take functions (`show`, `refuse`).
  The library runs the futures that are ready once, when it starts (`froglet_futures_settle` in
  `Tools/FletLlvm/runtime/fletllvm-lib.c`), and not after an event, in `fletllvm_lib_run`.
- FrogLight (10 December 2026) sends no `submit` for a form, so the button has the listener.
- It sends no `change` for a checkbox, so the box has `onClick`.

## Settings of the server

| Variable | Value |
|---|---|
| `SHARED_LIST_PORT` | the port, 8830 unless given |
| `SHARED_LIST_SHELF` | `file` (`data/list.json`, the default) or `memory` |
| `SHARED_LIST_PAGE` | the folder of the page, `out` unless given; `none` for a server without a page |
| `SHARED_LIST_ALLOW` | the address of a page served elsewhere that may call this server |

## The calls

Every call is `POST /call/<name>` with `Content-Type: application/json`. The answer is the whole list,
`{"version":2,"items":[{"id":1,"name":"Bread","quantity":2,"done":false,"addedBy":"Lily"}]}`.

| Call | Body | Answer |
|---|---|---|
| `changes` | the version that the page has: `2` | 200 with the list, or 204 when it is still that version |
| `add` | `{"name":"Bread","quantity":2,"addedBy":"Lily"}` | 200, or 400 with the rule that refuses, as text |
| `tick` | `{"id":1,"done":true}` | 200 |
| `remove` | the id: `1` | 200 |

A body of another type is a 415. The page asks `changes` every 200 ms: a handler of `std.http` ends with its answer, so the
server cannot speak first.

## Measuring it, or the same app in something else

The two scripts take an address, so they measure any program that answers the calls above and whose page has each item in an
element `data-part="item"` with its checkbox inside. Node 22 or later, no package.

```bash
SHARED_LIST_SHELF=memory node measure/server.mjs http://127.0.0.1:8830 ./shared-list
node measure/page.mjs http://localhost:8830/          # the server runs already, with the twenty items below
```

- **Before.** Build for release. Nothing else measures or compiles on the machine. The load average is noted at each pass.
- **Five passes**, each with a new process, or an empty cache. The result is the median, with the smallest and the largest.
- **First answer**: from the start of the process until `GET /` gives 200, asked again every millisecond.
- **Memory**: the resident pages (`ps`, `rss`) of the process and of all those it started. At rest: 2 s after twenty items were
  added. Under load: the most seen, looking every 500 ms.
- **Load**: 5 s for each kind, with 10 connections, then 100. A connection stays open and sends its next request when the
  last answer is whole. Three kinds: `GET /`, the whole list (`changes` with `-1`, twenty items), and a check (`tick`). What the
  program prints goes to `/dev/null`. The client is one Node process: when its share of a core is near 1, the server could do
  more than what is shown.
- **Size of the page**: every file that the browser asks for, but `/call/` and the icon. As written, with gzip at level 9 (each
  file alone), and as the server sent it.
- **The list is shown**: from the start of the navigation until the frame that follows the first item.
- **A click, until the other person sees it**: twenty clicks a pass, 300 to 700 ms apart at random, two pages in one
  browser. The end is the first frame where the second page has the new state.

`BROWSER` names a Chromium browser. It starts without a window, with a profile of its own. `PASSES`, `SECONDS` and `CLICKS`
change the numbers above.

### What it gave

MacBook with an M1 Pro, macOS 27, 27 December 2026, frog of 5117872db, the list in memory. The machine was in use: the load
average was 8 to 10 for the server and 6 to 7 for the page, and both programs ran under `nice`. The median of five passes, then the smallest
and the largest.

| The server | |
|---|---|
| Size of the program | 410,280 bytes; it links `libSystem` alone |
| First answer | 9.8 ms (7.6 to 15.2) |
| Memory at rest | 3.2 MB (1.1 to 3.2) |
| Memory under load | 3.5 MB (2.7 to 3.9) |

| Requests | Connections | A second | Median, ms | 95th percentile, ms |
|---|---|---|---|---|
| `GET /` | 10 | 23,174 (13,771 to 31,325) | 0.28 (0.26 to 0.41) | 0.90 (0.56 to 1.82) |
| `GET /` | 100 | 24,136 (14,232 to 34,271) | 3.47 (2.73 to 4.88) | 6.48 (4.05 to 15.8) |
| the whole list | 10 | 21,480 (17,201 to 27,005) | 0.35 (0.33 to 0.42) | 0.82 (0.57 to 1.13) |
| the whole list | 100 | 19,685 (9,725 to 25,640) | 4.38 (3.54 to 6.91) | 8.18 (5.14 to 28.1) |
| a check | 10 | 23,089 (7,074 to 27,854) | 0.38 (0.32 to 0.63) | 0.71 (0.51 to 4.41) |
| a check | 100 | 20,633 (8,187 to 26,198) | 4.47 (3.62 to 8.89) | 6.90 (5.14 to 28.3) |

No answer was wrong. The client used half a core.

| The page | |
|---|---|
| Size | 85,733 bytes; 26,721 with gzip at level 9; 86,614 sent, headers included |
| The list is shown | 62 ms (54 to 133) |
| A click, until the other person sees it: median | 109 ms (93 to 149) |
| A click, until the other person sees it: 95th percentile | 204 ms (191 to 214) |

The server sends the page as it is written: a body of `std.http` is a text, so it cannot be a compressed file.

## What the compiler could write

A third of this app only carries the calls: 107 of its 330 lines, without the styles and the tests. They are `party.flet` (14),
`party.web.flet` (33), `routes.flet` (22), the script in `index.html` (14), the JSON of each record in `list.flet` (7), and the
calls and the allowed address in `main.flet` (17). All of it follows from the type of four functions.

**The idea.** A function marked `server` is an ordinary Froglet function in a shared file. The page calls it like any other,
with `await`. One block of `project.pad` says where it runs. Nothing below exists yet.

```froglet
// src/party.flet
server fun add(item: NewItem): Listing {
    String? mistake = mistakeIn(item);
    if (mistake != null) { throw Error("REFUSED", mistake); }
    return keep(withItem(list, item));
}
```

```froglet
// the page, today                                   // the page, then
add(item, show, refuse);                             try { show(await add(item)); } catch (e) { refuse(e.message); }
```

```text
project shared_list {
    server {
        web     = "/"         // the server that gives the page; "https://list.example" for one that is elsewhere
        desktop = here        // in the same program: a plain call, no network
        allow   = "https://page.example"
    }
}
```

- The web build leaves the body out, with all that only the body uses, and puts a request in its place.
- The server's build adds the route. An argument of the wrong type is a 400 before the function runs.
- An Error thrown on the server is the same Error in the page. A call without `await` does not compile.
- What cannot be written as JSON, in a parameter or in the result, is refused where the function is declared.
- Where the list is kept stays what it is today: the contract `Shelf`, and a maker for each environment.
