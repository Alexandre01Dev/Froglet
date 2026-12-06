// set-int, C++: a std::unordered_set<int64_t>, the arithmetic checked as Froglet's is.
#include "froglet-bench.hpp"
#include <unordered_set>

int64_t bench_kernel(int64_t iterations) {
    std::unordered_set<int64_t> seen;
    int64_t checksum = 0;
    for (int64_t index = 0; index < iterations; index++) {
        int64_t value = checked::mul(index, 7919) % 4096;
        if (seen.insert(value).second)
            checksum = checked::add(checksum, value);
        if (seen.contains(value / 2))
            checksum = checked::add(checksum, 1);
        if (index % 5 == 0)
            seen.erase(checked::mul(index, 31) % 4096);
    }
    for (int64_t value : seen)
        checksum = checked::add(checksum, value);
    return checked::add(checksum, static_cast<int64_t>(seen.size()));
}
