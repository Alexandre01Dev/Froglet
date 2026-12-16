# Group the elements of a list by a key

Create each group the first time its key appears and store it in the map. `get(key, fallback)` returns the fallback without storing it, so adding to it is lost.

Output:
```text
{3: [fig, yam], 4: [kiwi, pear]}
```

Not: `byLength.get(w.length, group).add(w)` — prints `{}` instead.

Keywords: groupBy, group by, groupingBy, defaultdict(list), setdefault, computeIfAbsent, getOrPut, bucket
