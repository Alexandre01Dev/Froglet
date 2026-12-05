// map-int, Go: a port of Suite/Kernels/map-int.flet (1 024 Int keys counted in a map, then iterated), for
// compile-time measurements.
package main

import "fmt"

func kernel(iterations int64) int64 {
	counts := map[int64]int64{}
	for index := int64(0); index < iterations; index++ {
		key := (index * 7) % 1024
		if _, ok := counts[key]; ok {
			counts[key] = counts[key] + 1
		} else {
			counts[key] = 1
		}
	}
	var checksum int64 = 0
	for key, count := range counts {
		checksum += key * count
	}
	return checksum + int64(len(counts))
}

func main() {
	fmt.Println(kernel(1000))
}
