# Keep a map sorted by key

`SortedMap<K, V>` reads and writes like a Map but iterates its keys in ascending order; `first` and `last` are the smallest and largest keys.

Output:
```text
apple 5
fig 1
pear 3
apple pear
```

Not: `Map<String, Int>` for keys in order — prints `pear 3` / `apple 5` / `fig 1` instead.

Keywords: SortedMap, TreeMap, sorted dict, ordered map, key order, toSortedMap, OrderedDict, BTreeMap
