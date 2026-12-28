# A shared list: the page and its server in one project

Several people open the same list, for a party. Each can add an item, check it or remove it, and the others see it at once. The
page has one setting: the list lives **on this device**, or **on my server**. The rules, the functions and the page are the
same files in both cases, in a browser and in an app of the computer.

| File | What it is |
|---|---|
| `src/list.flet` | the records and the rules. The page and the server import this same file |
| `src/keeper.flet` | the functions of the list: `add`, `tick`, `remove`. They know nothing of HTTP |
| `src/shelf.flet`, `src/fileshelf.flet`, `src/deviceshelf.flet` | where a list is kept: a contract, `Shelf`, with a maker in memory, one in a file, and one on the device of the page |
| `src/party.flet` | the functions as the page awaits them: `Here` calls `keeper.flet` directly, `There` asks a server |
| `src/app.fletx`, `src/app.moss` | the page |
| `src/routes.flet`, `src/main.flet` | from a request to a function, and the server itself (`std.http`) |
| `src/wire.web.flet`, `src/device.web.flet`, `src/index.html` | what the page asks of a browser: a request, a server's events, its storage |
| `src/wire.native.flet`, `src/device.flet`, `desktop/` | the same in an app of the computer |

It needs a frog built from this branch: a server that speaks first (`response.events()`), an answer in bytes, a program that can be
moved and `await` in an app are all of 27 December 2026.

```bash
frog test tests                            # the rules, the answers, the addresses: no page and no network
node tests/page.mjs <folder>               # the page and the program together, in a browser without a window (Node 22)
```

## Where the list lives

| | On this device | On my server |
|---|---|---|
| In a browser | in its storage, for this page's address | at the address given, over HTTP |
| In the app | in `data/`, beside the app's library | the same |
| Who sees it | whoever uses this device | everybody who opens it, at once |
| Without a network | it works | the page says that the server does not answer, and tries again each second |

- **They are two lists.** Nothing is copied from one to the other, and the page always says which one it shows.
- **The choice is kept**, with the address. A page that a server gave begins with that server's list, an app with its own.
- **A click is shown at once**, before the server has answered: the page applies the rule of `list.flet` itself. When the
  server refuses, or does not answer, the click is taken back and the page says why. An item that is added waits for its number.

## Three ways to deliver it

The sources are the same in the three.

**Together.** One native program gives the page and answers its calls.

```bash
mkdir -p party
frog build --target web src -o party/out
gzip -9 -k -n party/out/*                          # sent to the browsers that take gzip; without them, the page goes as it is
frog build --native --release src/main.flet -o party/shared-list
party/shared-list                                  # http://localhost:8830/  (#Mint or #Moss: open it as somebody else)
```

`party` can be moved: the program has the `out` and the `data` that are beside it, wherever it is started from.

**Apart.** The page is a folder of files on any host. It begins with the server that `data-server` names, and the server lets that
page alone read its answers.

```bash
cp -R party/out page && rm page/*.gz
sed -i '' 's#data-server=""#data-server="http://localhost:8832"#' page/index.html
python3 -m http.server 8831 --bind 127.0.0.1 -d page &
SHARED_LIST_PORT=8832 SHARED_LIST_PAGE=none SHARED_LIST_ALLOW=http://localhost:8831 party/shared-list
```

**In an app.** The page is a native library in FrogLight, with the functions of the list in it.

```bash
mkdir -p app && cp desktop/desktop.html app/
frog build --lib desktop/desktop.fletx --shared --name desktop -o app/.lily/froglet --page app/desktop.html
froglight --site app --page desktop.html --app --grant froglet-native
```

- Froglet has no HTTP client yet: `desktop/wire.c` holds the conversation with the server, on a thread of its own, and
  `wire.native.flet` looks at what came twenty times a second. It speaks plain HTTP alone: an `https://` address does not answer
  in the app. A browser takes both.
- FrogLight sends no `submit` for a form and no `change` for a checkbox, so the button and the box have `onClick`.
- A second window of the same app works on a copy of the library in the system's temporary folder: its list of this device is
  another one, and goes with it.

## Settings of the server

| Variable | Value |
|---|---|
| `SHARED_LIST_PORT` | the port, 8830 unless given |
| `SHARED_LIST_ADDRESS` | `127.0.0.1` unless given: this computer alone. `0.0.0.0` lets in the whole network, where **anybody can change the list**: it asks for no password |
| `SHARED_LIST_SHELF` | `file` (`data/list.json`, the default) or `memory` |
| `SHARED_LIST_PAGE` | the folder of the page, `out` unless given; `none` for a server without a page |
| `SHARED_LIST_ALLOW` | the address of a page served elsewhere that may call this server |

## The calls

Every call is `POST /call/<name>` with `Content-Type: application/json`. The answer is the whole list,
`{"version":2,"items":[{"id":1,"name":"Bread","quantity":2,"done":false,"addedBy":"Lily"}]}`.

| Call | Body | Answer |
|---|---|---|
| `add` | `{"name":"Bread","quantity":2,"addedBy":"Lily"}` | 200, or 400 with the rule that refuses, as text |
| `tick` | `{"id":1,"done":true}` | 200 |
| `remove` | the id: `1` | 200 |
| `changes` | a version: `2` | 200 with the list, or 204 when it is still that version: for a program that asks, not for the page |

`GET /follow` stays open (`text/event-stream`): the whole list at once, then at each change. A body of another type is a 415.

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

MacBook with an M1 Pro, macOS 27, 27 December 2026. The machine was in use, with a load average of 7 to 14, so the two versions
took turns: **before** is this app as it was in the morning (frog of 5117872db: a page that asks five times a second, a server that
answers one request a turn), **now** is this one. The median of the passes, then the smallest and the largest.

| The page, twice three passes | Before | Now |
|---|---|---|
| A click, until the other person sees it: median | 96 and 116 ms | 9 and 11 ms |
| The same, 95th percentile | 203 and 201 ms | 18 and 29 ms |
| Sent, headers included | 86,614 bytes | 35,915 bytes |
| As written | 85,733 bytes | 120,841 bytes |
| The list is shown | 50 and 55 ms | 67 and 65 ms |
| Requests while nobody changes the list | 5 a second for each page | none |

The page has more to do than in the morning (the setting, the list on this device, the click shown at once): more code, which
is why the first list comes a little later.

| The server, five passes of 3 s, the list in a file | Before | Now |
|---|---|---|
| `GET /`, 10 connections, a second | 42,551 (40,584 to 53,314) | 75,289 (71,868 to 81,780) |
| `GET /`, 100 connections | 42,921 (41,343 to 46,883) | 85,891 (72,666 to 94,376) |
| the whole list, 10 connections | 32,403 (31,237 to 34,317) | 47,052 (40,428 to 52,540) |
| the whole list, 100 connections | 30,892 (29,987 to 36,629) | 53,407 (49,767 to 58,052) |
| a check, 10 connections | 8,273 (7,922 to 8,759) | 8,881 (7,732 to 9,287) |
| a check, 100 connections | 8,340 (7,409 to 8,823) | 8,209 (7,205 to 9,436) |

This table is of the server of `std.http` alone: the app of the morning, built with each of the two. A check writes the file
each time, which is all of its cost. No answer was wrong. Memory: 2.8 MB at rest, 3.7 MB under load, in both. The program has
427,512 bytes, and links `libSystem` alone.
