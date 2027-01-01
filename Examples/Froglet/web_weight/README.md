# web_weight: how light a page `frog build --target web` writes

`frog build --target web <file> -o <folder>` writes a page and its module (`<name>.js`), in JavaScript alone. With
`--no-direct-js`, or where a step does not know something, the module is the program's bytecode and one runtime,
`froglet-vm.js`, comes with it. By default both are cut to what the page uses:

- the module keeps only the functions its top-level code and `App`/`start` reach, and the constants that code names;
- the runtime keeps only the std.dom and std natives the module calls, the String/List/Map/number members it calls or
  reads, the interpreter cases of the operations it holds, and then the statements still referred to.

`--keep-all` turns every cut off: every function and constant of the module, and the whole runtime.

The two pages here are the measured set's smallest: `counter/` (a bounded counter) and `filter/` (a list filtered as
the person types). `measure/` holds the scratch tools that measured the cuts before they were written into the page
writer; they read modules and runtimes as files and are cross-checks, not part of the build.

## The bench: weight, behaviour, speed

These commands compare two frogs, or two forms of the same pages. `<frog>` is a native frog, or the folder that
`Site/design/page-compiler/build.sh` writes: the command line as JavaScript, much quicker to build again after a change
of the page writer. Each command takes a work folder and writes nowhere else.

```bash
cd Examples/Froglet/web_weight
node bench.mjs <frog> <work>                              # what a browser loads for each program: JavaScript, machine, CSS, HTML
node bench.mjs <frog> <work> app=<folder>:<input> --page-compiler --against <weights.json of an earlier run>
node check/check.mjs <frog> <work>                        # is anything lost? 73 programs, about ten seconds
node check/check.mjs <frog> <work> --no-direct-js         # the same pages on the machine
node check/check.mjs <frog> <work> --keep-all             # and with nothing cut
node check/forms.mjs <frog> <work>                        # every example of the documentation, in both forms: about six minutes
node check/compiler.mjs <frog> <work>                     # the largest page, in both forms: about four minutes, 2 GB
node speed.mjs before=<frog> after=<other frog> --work <work>     # the start, three loops, one click among 200 rows, by turns
```

**The check** builds the programs of `check/cases.mjs`, runs each page in the small DOM of
`Tests/Froglet.Js.Tests/Web/dom`, and compares every line with `check/expected/<name>.txt`: results, codes and texts
of errors, warnings of the build, functions called by their name, async, collections, events. A line may also be that
of `<name>.parity.txt` (the frog of the branch `claude/parite-frog-33e3df` names the parameter in FLET2005).
`apart.native.txt` is what `frog run` says where a page and a native program do not agree. `--write` keeps what the pages
do now as expected.

**The two forms.** `check/forms.mjs` builds each example of `Site/examples` for the web twice, with the machine and as JavaScript,
runs both pages and compares: what the build says, every line in its order, errors with their codes and texts, how the page
stops, what stays of it once its buttons, fields and keys have been used, and what its functions answer to JavaScript. Clock,
chance and identifiers are fixed. It lists the gaps by cause, with one line for each program in `<work>/results.jsonl`.
`--examples=<folder> --every` takes any other folder, each `.flet` and `.fletx` file of it as a program; names after the work
folder keep only those examples. A checkout without `Site/examples` names the folder of one that has it.

**The largest page.** `check/compiler.mjs` writes the compiler that a page of the site holds, 8,000 functions, as JavaScript alone,
compiles the examples of the documentation with it and compares every answer with the machine's. A large program meets what
small ones do not: it found an `else` that went to the wrong `if`, in one place out of 3.5 MB.

`check/losses.mjs` checks the check: it takes 35 things out of a page, one at a time, and says which the programs
notice (30; the other five change nothing that a program can see, and the file says why). `check/coverage.mjs` says
which operations and library functions of the machine the programs run.

`check/proofs.mjs` checks what the form without the machine rests on: it makes one proof of the lab always succeed, writes the pages again and
says which programs notice (35; three more change nothing that a program can show, and the file says why).
`check/browser.mjs <browser> <built folder>...` clicks through a built counter in a real browser without a window.

**The speed** is told in instructions carried out, which are the same whatever else the machine is doing, beside the
processor's time and the clock's. The programs are in `speed/`; `--page <name>=<folder>` adds the start of a page that is
already built.

### The module as JavaScript, without the machine

What `frog build --target web` writes (`Tools/FrogCliSelfHost/src/Cli/Direct`, Docs/froglet/web.md). All the JavaScript that a
page loads, in bytes of gzip 9, on 27 December 2026:

| page | `--no-direct-js` | as built |
|---|---|---|
| a counter with a clock and a disabled button | 15,773 | 1,562 |
| the site's counter | 16,918 | 4,481 |
| the site's pond | 17,763 | 5,463 |
| the site's list of tasks | 19,353 | 6,478 |
| the site's comparison page | 42,293 | 26,924 |
| the site's kit | 45,975 | 30,664 |
| Tools/ProjectWindow | 53,878 | 35,085 |

`speed.mjs`, instructions carried out against the machine: hello 0.27, counter 0.36, numbers 0.12, texts 0.15, records 0.08,
rows 0.12. In a browser the pages above hold 20 to 35 % less memory once they have settled.

`lab/` holds the prototypes that said what each idea would gain before it is written in Froglet. They rewrite pages
that are already built with `--no-direct-js`, and the check and the speed run on the result:

```bash
node <repository>/Site/design/page-compiler/runtime.mjs <repository>/Froglet.Js/Web/froglet-lib.js \
    <repository>/Tools/FrogCliSelfHost/web/froglet-vm.js <work>/runtime.mjs                        # the machine, whole
node --expose-internals lab/apply.mjs <work>/runtime.mjs <work of the check, or a built folder> <out>    # the same pages as JavaScript
node check/check.mjs - <out> --run-only
node lab/where.mjs <built folder>                 # where the bytes of a module go, and what it loses without each part
node lab/dense.mjs <built folder>                 # what a denser bytecode would weigh
node lab/names.mjs <built folder> <out>           # short names for styles and templates
node --expose-internals lab/shared.mjs <built folder>=<long.txt of lab/apply.mjs with LONG=1>...    # what pages would share
```

What they said on 24 December 2026, in bytes of gzip for all that a browser loads: hello and counter, then the windows of
two desktop applications, whose modules are 0.46 and 1.4 MB of bytecode today.

| | hello | counter | first window | second window |
|---|---|---|---|---|
| today | 9,720 | 16,356 | 120,639 | 301,247 |
| the module as JavaScript, with the pieces of the runtime it uses | 626 | 4,213 | 88,048 | 223,967 |
| and short names for styles and templates | 626 | 3,919 | 75,610 | 203,165 |
| and the texts of the other languages in files of their own | | | 60,451 | 170,197 |
| *or*, without all that, a denser bytecode with today's machine | | 15,465 | 90,816 | 224,378 |

`lab/apply.mjs` says at its head which variables of the environment leave a step out or name the functions a host calls.

## Commands

Bash, as run on the agents machine (Linux). `<frog>` is a native frog of this tree (`selfcompile.sh`'s `frog-next`):

```bash
cd <repository>
<frog> build --target web Examples/Froglet/web_weight/counter/app.fletx -o /tmp/ww/counter --no-direct-js
<frog> build --target web Examples/Froglet/web_weight/counter/app.fletx -o /tmp/ww/counter-all --keep-all
head -c 200 /tmp/ww/counter/froglet-vm.js      # the usage line: /*fvm <check> n=<natives> m=<members> o=<operations>*/
# the weight of four pages, cut and --keep-all, raw / gzip -9 / brotli 11, each opened in headless Chromium
bash Tools/FrogCliSelfHost/tests/PageSize.sh <frog> /tmp/ww/size
```

PowerShell, not run (no Chromium or native frog on the Windows machine):

```powershell
frog build --target web Examples\Froglet\web_weight\counter\app.fletx -o $env:TEMP\ww\counter --no-direct-js
frog build --target web Examples\Froglet\web_weight\counter\app.fletx -o $env:TEMP\ww\counter-all --keep-all
Get-Content $env:TEMP\ww\counter\froglet-vm.js -TotalCount 1
```

## Before and after

This table and the next are of the cuts of the machine (`--no-direct-js`), measured before the module was JavaScript.

`PageSize.sh` with the native frog of this tree, bytes raw / gzip -9 / brotli 11 of everything the page loads
(html, css, module, runtime). "Before" is `--keep-all`, which writes what every build wrote before the cuts.

| page (source) | before (`--keep-all`) | after (as built) | saved, raw / brotli |
|---|---|---|---|
| counter (`web_weight/counter/app.fletx`) | 79,683 / 22,978 / 19,920 | 36,905 / 12,808 / 11,122 | 54 % / 44 % |
| filter (`web_weight/filter/app.fletx`) | 81,247 / 23,304 / 20,201 | 46,520 / 15,080 / 13,074 | 43 % / 35 % |
| include-html (`web_one_runtime/main.flet`) | 93,374 / 24,073 / 20,713 | 34,197 / 11,232 / 9,843 | 63 % / 52 % |
| shared-store (`fletx/shared-store/app.fletx`) | 79,640 / 22,641 / 19,681 | 43,275 / 14,058 / 12,280 | 46 % / 38 % |

The counter as built: `froglet-vm.js` 25,699 raw (8,154 brotli), `app.js` 9,524 (2,323), html and css 1,682 (645).

Every build, cut or not, passes its browser check with the network blocked: counter `#value` reads `2` after two
clicks, filter `#matches` reads `2 matches` after typing `an`, include-html `#total` reads
`2 x 2.5 = 5 (half: 2.5, pairs: 1)` after two clicks, shared-store `p` reads `Selected: `.

After the MOSS theme fix (branch `feat/real-apps-web`) the four pages as built are byte for byte the same, except the
first line of `froglet-vm.js`: its check of the whole runtime changed because the runtime gained the std.project
natives. That moves brotli by a few bytes. Their `--keep-all` totals grow by 119 bytes raw, the same natives. None of
the four pages' MOSS uses a theme, so their CSS did not grow.

## A real application

The project window (`Tools/ProjectWindow/src`, the page frog shows for `frog new --gui`) is the largest `.fletx`
application of the repository. Both frogs refuse it as committed: std.dom's global `location` (2026-12-10) conflicts
with its store's field `location` (FLET1308). `tests/WebApps.sh` builds a copy with the field renamed. Bytes raw /
gzip -9 / brotli 11 of everything the page loads, with the native frog of `feat/real-apps-web`:

| file | as built | `--keep-all` | C# frog |
|---|---|---|---|
| runtime (`froglet-vm.js` / `froglet-page.js`) | 28,695 / 9,991 / 8,933 | 49,193 / 15,917 / 14,106 | 879 / 534 / 441 |
| `project.js` | 185,160 / 33,272 / 26,185 | 211,546 / 37,085 / 28,957 | 211,462 / 39,111 / 30,354 |
| `project.css` | 46,029 / 5,400 / 4,740 | 46,029 / 5,400 / 4,740 | 25,859 / 5,749 / 4,912 |
| `project.html` | 14,517 / 2,625 / 2,076 | same | 14,592 / 2,652 / 2,106 |
| `project.webmanifest` | 197 / 151 / 109 | same | same |
| total | 274,598 / 51,439 / 42,043 | 321,482 / 61,178 / 49,988 | 252,989 / 48,197 / 37,922 |

At this measure the CSS was larger raw than the C#'s and smaller compressed. The C# writes one class per declaration
(`.lf-<hash>`), shared by every style that uses it. This frog wrote one class per style (`.moss-card`), which repeats
declarations that compress well, and which two sheets of a page could both have. Since then it writes the C#'s classes:
the same sheet is 25,859 raw and 4,913 brotli (gzip and brotli of the file alone, the rest of the table not measured
again). Before the theme fix this frog's CSS was 19,646 raw: it had no dark theme. The three views
compared below now match the C#'s in both schemes.

Opened in headless Chromium with the network blocked, the C#'s build and this frog's show the same visible text. Each
of the 59, 50 and 98 elements has the same computed display, color, background, padding, margin, font-size,
font-weight, border, gap and radius, in light and in dark. The three places are the home view, Libraries with its
detail pane, and the create form with "More options" open (the window has no dialog). With the CSS from before the fix,
58 of 59 elements differ in dark.

Bash, as run on the agents machine (Linux); `<frog>` is selfcompile.sh's `frog-next`, `<C# frog>` the C# frog built
with MOSS:

```bash
cd <repository>
bash Tools/FrogCliSelfHost/tests/WebApps.sh <frog> <C# frog> /tmp/wa          # makes /tmp/wa/copy/ProjectWindow
(cd /tmp/wa/copy/ProjectWindow/src && <frog> build --target web . -o /tmp/pw)
(cd /tmp/wa/copy/ProjectWindow/src && <frog> build --target web . -o /tmp/pw-all --keep-all)
node Tools/FrogCliSelfHost/tests/page_size.mjs /tmp/pw /tmp/pw-all
PAGE_SIZE_EXTRA="project-window|/tmp/wa/copy/ProjectWindow/src|project.html|click:nav>button:nth-of-type(2)|h1|Libraries" \
    bash Tools/FrogCliSelfHost/tests/PageSize.sh <frog> /tmp/ww/size
```

PowerShell, not run (no Chromium or native frog on the Windows machine):

```powershell
Set-Location <copy>\ProjectWindow\src
frog build --target web . -o $env:TEMP\pw
frog build --target web . -o $env:TEMP\pw-all --keep-all
```

## Several builds into one folder

With `--no-direct-js`. A page in JavaScript alone shares nothing with its neighbours.

There is one `froglet-vm.js` per folder. Its first line says what it was cut for:
`/*fvm <check of the whole runtime> n=<natives> m=<members> o=<operations>*/`. A build into a folder that already holds
one reads that line and writes the union of what both builds use, so a page built earlier still finds what it calls.
A `froglet-vm.js` without that line, or with the line of another frog's runtime (the check differs), makes the build
write the whole runtime: the build cannot know what the pages already there need.

`Tools/FrogCliSelfHost/tests/Html.sh` checks this: a program's page, then a screen's page built into the same folder,
both opened in the browser; a folder holding a runtime with no usage line and one with another runtime's line, both
given the whole runtime.

## Shrinking it again

The union only grows. To get a folder's runtime back to what its pages use now, build them again into a new folder (or
delete `froglet-vm.js` first, then build every page of the folder, in one `frog build` of the folder or one after the
other). `--keep-all` gives the whole runtime at any time.
