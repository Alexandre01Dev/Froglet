# Catch different error types differently

Several `catch (e: Type)` blocks are tried in order and the first that fits wins, so the most specific type goes first. A `catch (e: Error)` placed first takes everything, and the compiler does not warn.

Output:
```text
network down for frog.example
other problem: ARGUMENT
```

Not: `catch (NetworkError e)` — refused with `FLET1103: Expected CloseParenthesisToken, found IdentifierToken.`; not `catch (e: Error)` before `catch (e: NetworkError)` — prints `other problem: NetworkError` instead of `network down for frog.example`

Keywords: multiple catch, typed catch, catch order, exception hierarchy, except clauses, catch specific
