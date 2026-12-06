// sort, C++: the same Lomuto quicksort on a std::vector<int64_t> — not std::sort, which is another algorithm. The
// arithmetic is checked as Froglet's is; the indexing is not bounds-checked, as operator[] never is.
#include "froglet-bench.hpp"
#include <utility>
#include <vector>

static int64_t partition(std::vector<int64_t> &values, int64_t low, int64_t high) {
    int64_t pivot = values[high];
    int64_t i = low;
    for (int64_t j = low; j < high; j++) {
        if (values[j] < pivot) {
            std::swap(values[i], values[j]);
            i++;
        }
    }
    std::swap(values[i], values[high]);
    return i;
}

static void quicksort(std::vector<int64_t> &values, int64_t low, int64_t high) {
    if (low < high) {
        int64_t middle = partition(values, low, high);
        quicksort(values, low, checked::sub(middle, 1));
        quicksort(values, checked::add(middle, 1), high);
    }
}

int64_t bench_kernel(int64_t iterations) {
    std::vector<int64_t> values;
    int64_t seed = 12345;
    for (int64_t index = 0; index < iterations; index++) {
        seed = checked::add(checked::mul(seed, 1103515245), 12345) % 2147483648LL;
        values.push_back(seed % 100000);
    }
    quicksort(values, 0, static_cast<int64_t>(values.size()) - 1);
    int64_t checksum = 0;
    for (size_t position = 0; position < values.size(); position++)
        checksum = checked::add(checksum, checked::mul(values[position], static_cast<int64_t>(position % 7 + 1)));
    return checksum;
}
