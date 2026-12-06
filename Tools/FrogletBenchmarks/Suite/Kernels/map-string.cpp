// map-string, C++: a std::unordered_map<std::string, int64_t> keyed by "k" + std::to_string(i % 256); the key is
// short enough for the small-string buffer, so building it allocates nothing, and operator[] copies it only when
// it inserts. The arithmetic is checked as Froglet's is.
#include "froglet-bench.hpp"
#include <string>
#include <unordered_map>

int64_t bench_kernel(int64_t iterations) {
    std::unordered_map<std::string, int64_t> totals;
    for (int64_t index = 0; index < iterations; index++) {
        std::string key = "k" + std::to_string(index % 256);
        int64_t &total = totals[key];
        total = checked::add(total, index % 7);
    }
    int64_t checksum = 0;
    for (const auto &[key, total] : totals)
        checksum = checked::add(checksum, checked::mul(total, static_cast<int64_t>(key.size())));
    return checked::add(checksum, static_cast<int64_t>(totals.size()));
}
