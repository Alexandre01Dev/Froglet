Write a function `parseNumber` that takes a string and returns a `Result`: `Ok` with the integer the string spells in decimal (one or more digits, optionally preceded by a single `-`), or `Err` with an error message, a string: `empty` for the empty string and `not a number` for anything else that is not such a spelling, `-` alone included.

Then write `sumAll`, which takes a list of strings and returns a `Result`: `Ok` with the sum of their numbers, or the `Err` of the first string that does not parse. Use the `?` operator to pass that error on.
