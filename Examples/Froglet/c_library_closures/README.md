# Closures over records, in a C library

`tree.flet` draws a small process tree. Each row is drawn by a closure that captures its process, as `.fletx` markup
lowers `{for (p in processes) ...}`. The process is a record of another module (`processes.flet`, included as `ps`)
that holds two Strings, a list of Strings and an optional note. `frog build --lib` turns it into a C library, and
`main.c` calls it. The ABI is [Docs/froglet/c-abi.md](../../../Docs/froglet/c-abi.md).

```bash
frog build --lib tree.flet -o build
cc -std=c11 -I build main.c build/libtree.a -lm -o tree
./tree
```

The virtual machine gives the same answers:

```bash
frog run tree.flet --entry render
frog run tree.flet --entry widest
frog run tree.flet --entry childCount
```

## What it prints

```text
init (system), 2 children: shell, logger
shell (user), 1 child: editor [interactive]
logger (system), 0 children
widest name: logger
children: 3
```

- `render`: one closure per process, each capturing a `ps.Process`; the closures are called through a function value.
- `widest`: a closure that captures the list of processes and returns one of them (`fun(): ps.Process`).
- `childCount`: a `List<String>` that comes back from a call through a function value keeps its type, so its
  `length` is read natively.

Before December 2026, the C backend refused all three with FLETC1501 ("no representation for 'List<ps.Process>'"):
a captured variable kept the type as written (`ps.Process`), which names nothing once the modules are linked.
