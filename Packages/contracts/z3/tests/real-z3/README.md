# Answers recorded from the real Z3

These are what the real Z3 printed for three obligations, kept byte for byte. They were recorded on 2026-12-19 with
Z3 5.5.0 for Windows x64 (`z3-5.5.0-x64-win.zip`, SHA-256 `973a2821…ee5a`, the archive `z3/release.flet` pins), run
as the package runs it: `z3 -smt2 -T:5 <script>`, and `-T:1` for the timeout.

Section 6b of `../run.sh` hands each one back to the package through `replay-z3.sh`, so the package's reading of real
output is checked on every machine, with or without a z3.

| Answer | Obligation | What the real Z3 printed |
|---|---|---|
| `square.out` | `Examples/Froglet/contracts-z3/obligations/square.ensures.1.obligation` | `unsat`, then an `(error ...)` line: `(get-model)` after `unsat` has no model |
| `pagesFor.out` | `Examples/Froglet/contracts-z3/obligations/pagesFor.ensures.1.obligation` | `sat`, then a model with `count`, `perPage`, `result`, and a `div0` function Z3 adds for division |
| `cube.out` | `cube.smt2` (a non-linear goal Z3 cannot settle in one second) | `timeout` |

All three end their lines with CRLF, as Z3 prints them on Windows.
