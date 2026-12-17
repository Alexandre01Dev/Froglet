# web_weight: how light a page `frog build --target web` writes

`frog build --target web <file> -o <folder>` writes a page, its module (`<name>.js`, the program's bytecode) and one
runtime, `froglet-vm.js`. By default both are cut to what the page uses:

- the module keeps only the functions its top-level code and `App`/`start` reach, and the constants that code names;
- the runtime keeps only the std.dom and std natives the module calls, the String/List/Map/number members it calls or
  reads, the interpreter cases of the operations it holds, and then the statements still referred to.

`--keep-all` turns every cut off: every function and constant of the module, and the whole runtime.

The two pages here are the measured set's smallest: `counter/` (a bounded counter) and `filter/` (a list filtered as
the person types). `measure/` holds the scratch tools that measured the cuts before they were written into the page
writer; they read modules and runtimes as files and are cross-checks, not part of the build.

## Commands

Bash, as run on the agents machine (Linux). `<frog>` is a native frog of this tree (`selfcompile.sh`'s `frog-next`):

```bash
cd <repository>
<frog> build --target web Examples/Froglet/web_weight/counter/app.fletx -o /tmp/ww/counter
<frog> build --target web Examples/Froglet/web_weight/counter/app.fletx -o /tmp/ww/counter-all --keep-all
head -c 200 /tmp/ww/counter/froglet-vm.js      # the usage line: /*fvm <check> n=<natives> m=<members> o=<operations>*/
# the weight of four pages, cut and --keep-all, raw / gzip -9 / brotli 11, each opened in headless Chromium
bash Tools/FrogCliSelfHost/tests/PageSize.sh <frog> /tmp/ww/size
```

PowerShell, not run (no Chromium or native frog on the Windows machine):

```powershell
frog build --target web Examples\Froglet\web_weight\counter\app.fletx -o $env:TEMP\ww\counter
frog build --target web Examples\Froglet\web_weight\counter\app.fletx -o $env:TEMP\ww\counter-all --keep-all
Get-Content $env:TEMP\ww\counter\froglet-vm.js -TotalCount 1
```

## Before and after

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

## Several builds into one folder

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
