// objects, C++: a class with a constructor and a member function; the two objects never escape, so they live on
// the stack, which is what a C++ programmer writes. The arithmetic is checked as Froglet's is.
#include "froglet-bench.hpp"

namespace {
class Vector final {
public:
    Vector(int64_t x, int64_t y) : x_(x), y_(y) {}

    int64_t dot(const Vector &other) const {
        return checked::add(checked::mul(x_, other.x_), checked::mul(y_, other.y_));
    }

private:
    int64_t x_;
    int64_t y_;
};
}

int64_t bench_kernel(int64_t iterations) {
    int64_t checksum = 0;
    for (int64_t index = 0; index < iterations; index++) {
        Vector a(index % 97, index % 13);
        Vector b(index % 7, 3);
        checksum = checked::add(checksum, a.dot(b));
    }
    return checksum;
}
