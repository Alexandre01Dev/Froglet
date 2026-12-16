Write a class `Account`. `Account(owner)` creates an account for an owner (a string) with a balance of 0. Its methods:

- `deposit(amount)` adds an integer amount to the balance and returns nothing;
- `withdraw(amount)` takes an integer amount and returns a boolean: when the balance holds at least that amount, it subtracts it and returns true; otherwise it changes nothing and returns false;
- `balance()` returns the balance, an integer;
- `statement()` returns the text `<owner>: <balance>`, such as `Ada: 70`.
