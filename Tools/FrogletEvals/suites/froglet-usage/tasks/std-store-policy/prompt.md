# Choose what a reload does with removed or retyped fields

`store.OnRemoved` (`drop`, the default, or `refuse`) and `store.OnRetyped` (`reset`, the default, or `refuse`) are the policies a host passes when it loads new code; they are enums, compared with `==` and printed in lower case.

Signatures:
```froglet
module std.store
export enum OnRemoved { drop, refuse }
export enum OnRetyped { reset, refuse }
```

Output:
```text
true
false true
drop refuse
```

Not: `"${removed}" == "Refuse"` — prints `true true` instead of `false true`.

Keywords: OnRemoved, OnRetyped, reload policy, hot reload, refuse, drop, reset, enum, std.store
