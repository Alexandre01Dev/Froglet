# Tally votes and find the winner, ties included

Count with `counts.get(name, 0) + 1`, then walk the map once for the highest count and once more for every name that has it, so a tie is reported rather than settled by order.

Output:
```text
{kiwi: 2, fig: 2, lime: 1}
[kiwi, fig] [lime] []
```

Not: `keep the first name with the highest count` — prints `[kiwi] [lime] []` instead of `[kiwi, fig] [lime] []`.

Keywords: vote tally, count votes, election, winner, tie, max by count, Counter.most_common, Map
