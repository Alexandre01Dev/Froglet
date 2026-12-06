// map-int, C++: a std::unordered_map<int64_t, int64_t> updated through operator[] (one lookup per update), the
// arithmetic checked as Froglet's is.
#include "froglet-bench.hpp"
#include <unordered_map>

int64_t bench_kernel(int64_t iterations) {
    std::unordered_map<int64_t, int64_t> counts;
    for (int64_t index = 0; index < iterations; index++) {
        int64_t &count = counts[checked::mul(index, 7) % 1024];
        count = checked::add(count, 1);
    }
    int64_t checksum = 0;
    for (const auto &[key, count] : counts)
        checksum = checked::add(checksum, checked::mul(key, count));
    return checked::add(checksum, static_cast<int64_t>(counts.size()));
}
