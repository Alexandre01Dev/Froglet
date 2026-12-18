# Keep an inventory with stock that cannot go below zero

A class holds a `Map<String, Int>` of stock; `remove` returns a `Result` so the caller must handle a refusal. Reading a missing key with `stock[name]` fails (FLET2502): use `stock.get(name, 0)`.

Output:
```text
ok, 2 left refused: only 2 pear left refused: only 0 plum left
{apple: 2, pear: 2}
```

Not: `remove without the count > have check` — prints `ok, 2 left ok, -1 left ok, -1 left` instead of `ok, 2 left refused: only 2 pear left refused: only 0 plum left`.

Keywords: inventory, stock, class, Map, Result, Ok, Err, validation, shop, warehouse
