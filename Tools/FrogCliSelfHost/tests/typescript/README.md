# Cases of the TypeScript front end

Small programs that a review, three repairs and their join wrote on 24 December 2026, each with what Node 22 prints, or with the reason why frog refuses it.
They look for programs that are accepted and give another result than Node, so they say more about faults than about everyday code.

| Folder | What it holds |
|---|---|
| `review/<reader>/` | the cases of the review: `syntax`, `meaning` (values and statements), `types` (classes, scopes, narrowing), `host` (modules, packages, the editor; folders are whole projects) |
| `cases/<part>/` | the cases that the repairs added |
| `findings/<reader>.txt` | the 192 findings, with the trace and the repair proposed: `[s..]`, `[m..]`, `[t..]`, `[h..]` |
| `tools/` | the bench and its helpers. **Their paths are those of the Mac they were written on**: read the first lines, then change `H`, `T` and `frog` |

`name.ts` stands beside `name.expected` (all that Node prints: `node --experimental-transform-types name.ts`) or `name.refused` (frog must refuse it, at the right place, with that message or a better one).

**With a frog that is built**, `tools/cases.py <frog> <work folder> [--native] [pattern...]` tries them all, and holds no path of a Mac: a program that imports forty cases at a time, then alone each one that gave something else.
The front end alone is quicker to make while working on it: `tools/bench.py <bench folder> [--build] [--show] [pattern...]` writes the Froglet of each case with the front end alone (`tools/tswrite.flet`, built by frog) and compares what it prints.
A bench folder holds `tswrite.flet` and a link `TypeScript` to `Tools/FletSelfHost/Bundled/interop.typescript/front`.
`tools/fuzz.py <seed> <count> <file>` writes random programs that frog should take; `tools/fuzzrun.py <seed> <count>` compares them with Node.

The tests that `Foreign.sh` runs are elsewhere: `tests/foreign/typescript-*`.
