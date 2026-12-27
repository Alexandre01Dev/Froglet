package main

import "fmt"

type node struct {
	value int64
	next  *node
}

func seedValue(x int64) int64 {
	a, b := &node{value: x}, &node{}
	a.next, b.next = b, a
	return b.next.value
}

func main() {
	var roots [64]*node
	var sum, s int64 = 0, 17
	for batch := 0; batch < 16384; batch++ {
		s = (s * 48271) % 2147483647
		step := 2*int(s%32) + 1
		for i := range roots {
			roots[i] = &node{value: seedValue(s + int64(i))}
		}
		for i, a := range roots {
			a.next = roots[(i+step)%64]
		}
		for j := 0; j < 16; j++ {
			s = (s * 48271) % 2147483647
			roots[s%64].next = roots[(s/64)%64]
		}
		x, y := roots[(s/4096)%64], roots[(s/262144)%64]
		clear(roots[:])
		sum += x.next.value
		x.next = x
		sum += y.next.next.value
	}
	fmt.Println(sum)
}
