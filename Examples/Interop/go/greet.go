// A library in Go for programs in any language: `go build -buildmode=c-shared` makes it, with its header.
package main

import (
	"C"
	"strings"
)

// Greet says hello, loudly.
//
//export Greet
func Greet(name *C.char) *C.char {
	return C.CString("HELLO " + strings.ToUpper(C.GoString(name)))
}

// Fib gives the nth number of Fibonacci.
//
//export Fib
func Fib(n int64) int64 {
	a, b := int64(0), int64(1)
	for ; n > 0; n-- {
		a, b = b, a+b
	}
	return a
}

func main() {}
