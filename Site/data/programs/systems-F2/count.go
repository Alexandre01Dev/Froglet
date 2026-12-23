package main

import (
	"fmt"
	"sync"
)

var count = 0

func bump(n int) {
	for i := 0; i < n; i++ {
		count++
	}
}

func main() {
	var tasks sync.WaitGroup
	for t := 0; t < 4; t++ {
		tasks.Go(func() { bump(200000) })
	}
	tasks.Wait()
	fmt.Println(count, "of 800000")
}
