# Change every value of a map

A map cannot change while a `for` walks it, not even an existing key's value: take the keys as a list first, then update.

Output:
```text
{tea: 6, cake: 10}
```

Not: `for (item, price in prices) { prices[item] = price * 2 }` — fails at run time with `FLET2504: A collection cannot be modified while it is being iterated.`

Keywords: update values, modify while iterating, ConcurrentModificationException, replaceAll, transform in place, mutate map
