# Model a bank account that refuses overdrafts

Change the balance only through methods that answer with a `Result`; use `?` to stop at the first refusal in a sequence of operations. Money in whole cents avoids Float rounding.

Output:
```text
Ok(500) Err(insufficient funds: 1000 available) Err(deposit must be positive)
```

Not: `withdraw without the amount > this.cents check` — prints `Ok(500) Ok(-500) Err(deposit must be positive)` instead of `Ok(500) Err(insufficient funds: 1000 available) Err(deposit must be positive)`.

Keywords: bank account, balance, overdraft, Result, Ok, Err, ? operator, class, money, cents
