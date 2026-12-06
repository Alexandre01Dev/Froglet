// dispatch, C++: an abstract base class and two final classes in a std::vector<std::unique_ptr<Shape>>, every call
// virtual. The arithmetic is checked as Froglet's is.
#include "froglet-bench.hpp"
#include <memory>
#include <vector>

namespace {
class Shape {
public:
    virtual ~Shape() = default;
    virtual int64_t area() const = 0;
};

class Square final : public Shape {
public:
    explicit Square(int64_t side) : side_(side) {}
    int64_t area() const override { return checked::mul(side_, side_); }

private:
    int64_t side_;
};

class Rect final : public Shape {
public:
    Rect(int64_t width, int64_t height) : width_(width), height_(height) {}
    int64_t area() const override { return checked::mul(width_, height_); }

private:
    int64_t width_;
    int64_t height_;
};
}

int64_t bench_kernel(int64_t iterations) {
    std::vector<std::unique_ptr<Shape>> shapes;
    for (int64_t index = 0; index < 64; index++) {
        if (index % 2 == 0)
            shapes.push_back(std::make_unique<Square>(index % 13));
        else
            shapes.push_back(std::make_unique<Rect>(index % 7, index % 11));
    }
    int64_t checksum = 0;
    int64_t passes = iterations / 64;
    for (int64_t pass = 0; pass < passes; pass++)
        for (const auto &shape : shapes)
            checksum = checked::add(checksum, shape->area());
    return checksum;
}
