# Restart every actor of a group when one fails

`Strategy.OneForAll` restarts every actor the Supervisor supervises when one of them fails, so they all start again from their initial state; `OneForOne` restarts only the one that failed.

Signatures:
```froglet
module std.actors
export enum Strategy { OneForOne, OneForAll }
```

Output:
```text
left 0, right 0
```

Not: `Strategy.OneForOne` — prints `left 0, right 4` instead of `left 0, right 0`.

Keywords: OneForAll, one_for_all, OneForOne, restart strategy, supervision, OTP, linked actors, std.actors
