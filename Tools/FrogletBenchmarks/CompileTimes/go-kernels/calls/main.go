// calls, Go: a port of Suite/Kernels/calls.flet (the same doubly recursive fib), for compile-time measurements.
package main

import "fmt"

func fib(n int64) int64 {
	if n < 2 {
		return n
	}
	return fib(n-1) + fib(n-2)
}

func kernel(iterations int64) int64 {
	var checksum int64 = 0
	for index := int64(0); index < iterations; index++ {
		checksum += fib(10 + index%8)
	}
	return checksum
}

func main() {
	fmt.Println(kernel(1000))
}
