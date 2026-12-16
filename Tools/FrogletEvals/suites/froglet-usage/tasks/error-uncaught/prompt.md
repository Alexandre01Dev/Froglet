# What happens after an error nobody catches

An uncaught error stops the whole program at once, with its code and message, and nothing after it runs. Catch it where the program can carry on.

Output:
```text
declined: cannot pay 30
left: 7
```

Not: a `safePay` that just returns `pay(balance, amount)` — fails at run time with `FUNDS: cannot pay 30`

Keywords: uncaught exception, crash, program stops, unhandled error, panic, top-level error
