# several-files/tests

A project with a module (`counter.flet`), a program using it (`main.flet`) and its tests (`counter_test.flet`).
`frog test` runs every `*_test.flet`: each function `test…` without parameters is a test, on a fresh machine.

Run: frog test | sed -E 's/ \([0-9]+ ms\)$//; s/ · [0-9]+ ms$//'

The `sed` only removes the timings, which change from run to run; alone, `frog test` is the command.
Change first: write `<module>_test.flet` next to your module, with `fun testSomething() { assert(...) }`.
