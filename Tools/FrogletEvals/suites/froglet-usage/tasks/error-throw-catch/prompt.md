# Throw an error and catch it

`throw Error(code, message)` raises an error and `catch (e: Error)` handles it, with `e.code` and `e.message`; there is no `Exception` type. Throwing a bare string compiles, but its code becomes `FLET4000`.

Output:
```text
7
refused: FUNDS - cannot take 30 from 10
the program goes on
```

Not: `catch (e: Exception)` — refused with `FLET1238: A catch parameter must have type Error or an Error subclass.`; not `throw IllegalArgumentException("...")` — refused with `FLET1204: Undefined function 'IllegalArgumentException'.`; not `throw "cannot take ..."` — prints `refused: FLET4000 - cannot take 30 from 10` instead of `refused: FUNDS - cannot take 30 from 10`

Keywords: throw, raise, try catch, exception, Error, Exception, catch block, error handling
