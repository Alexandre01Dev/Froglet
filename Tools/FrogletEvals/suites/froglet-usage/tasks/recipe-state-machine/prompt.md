# Write a small state machine with an enum and match

An enum lists the states and a `match` decides the next one; a match over an enum must cover every variant, so a forgotten state is a compile error. Return the new state instead of changing a global.

Output:
```text
push -> Locked
coin -> Unlocked
coin -> Unlocked
push -> Locked
push -> Locked
```

Not: `Turnstile.Unlocked => if (input == "coin") Turnstile.Locked else ...` — prints `coin -> Locked` instead of `coin -> Unlocked`.

Keywords: state machine, FSM, finite state machine, enum, match, switch, transitions, turnstile
