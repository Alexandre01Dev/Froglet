## A library in Nim for programs in any language. libgreet.h says to them what it has.
import std/strutils

var said: string

proc greet(name: cstring): cstring {.exportc, dynlib, cdecl.} =
  ## Says hello, loudly. The text is there until the next call.
  said = "HELLO " & toUpperAscii($name)
  said.cstring

proc fib(n: int64): int64 {.exportc, dynlib, cdecl.} =
  ## The nth number of Fibonacci.
  var next = 1'i64
  for _ in 1 .. n:
    (result, next) = (next, result +% next)
