// sort, Rust: the same Lomuto quicksort, written on slices (`split_at_mut`) rather than on index pairs; the
// partitions and swaps are the same, so is the sorted result. Not `sort_unstable`, which is another algorithm.

fn partition(values: &mut [i64]) -> usize {
    let high = values.len() - 1;
    let pivot = values[high];
    let mut i = 0;
    for j in 0..high {
        if values[j] < pivot {
            values.swap(i, j);
            i += 1;
        }
    }
    values.swap(i, high);
    i
}

fn quicksort(values: &mut [i64]) {
    if values.len() > 1 {
        let middle = partition(values);
        let (low, high) = values.split_at_mut(middle);
        quicksort(low);
        quicksort(&mut high[1..]);
    }
}

pub fn kernel(iterations: i64) -> i64 {
    let mut values: Vec<i64> = Vec::new();
    let mut seed: i64 = 12345;
    for _ in 0..iterations {
        seed = (seed * 1103515245 + 12345) % 2147483648;
        values.push(seed % 100000);
    }
    quicksort(&mut values);
    let mut checksum: i64 = 0;
    for (position, value) in values.iter().enumerate() {
        checksum += value * (position as i64 % 7 + 1);
    }
    checksum
}
