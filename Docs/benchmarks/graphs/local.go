package main

import "fmt"

type vertex struct {
	value int64
	next  *vertex
}

func pair(x, y int64) *vertex {
	left, right := &vertex{value: x}, &vertex{value: y}
	left.next, right.next = right, left
	return right
}

func main() {
	var s, sum int64 = 17, 0
	for i := int64(0); i < 1000000; i++ {
		s = (s * 48271) % 2147483647
		sum += pair(s, i).next.value
	}
	fmt.Println(sum)
}
