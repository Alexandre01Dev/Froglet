// sort, Go: a port of Suite/Kernels/sort.flet (the same Lomuto quicksort on a slice filled by the same linear
// congruential generator), for compile-time measurements.
package main

import "fmt"

func partition(values []int64, low, high int) int {
	pivot := values[high]
	i := low
	for j := low; j < high; j++ {
		if values[j] < pivot {
			values[i], values[j] = values[j], values[i]
			i++
		}
	}
	values[i], values[high] = values[high], values[i]
	return i
}

func quicksort(values []int64, low, high int) {
	if low < high {
		middle := partition(values, low, high)
		quicksort(values, low, middle-1)
		quicksort(values, middle+1, high)
	}
}

func kernel(iterations int64) int64 {
	values := []int64{}
	var seed int64 = 12345
	for index := int64(0); index < iterations; index++ {
		seed = (seed*1103515245 + 12345) % 2147483648
		values = append(values, seed%100000)
	}
	quicksort(values, 0, len(values)-1)
	var checksum int64 = 0
	for position, value := range values {
		checksum += value * (int64(position)%7 + 1)
	}
	return checksum
}

func main() {
	fmt.Println(kernel(1000))
}
