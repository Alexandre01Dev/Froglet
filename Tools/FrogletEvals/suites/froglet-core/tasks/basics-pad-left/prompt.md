Write a function `padLeft` with three parameters, in this order: `text` (a string), `width` (an integer) and `fill` (a string of one character, which is a single space when the caller leaves it out). It returns `text` preceded by as many copies of `fill` as needed to make it `width` characters long; a text that is already that long, or longer, is returned unchanged.

Callers may pass the arguments by name, in any order: with `width` 3, `text` "7" and `fill` "0" given by name, it returns `007`.
