// cppedges — every construct frog bind decides about in a header-only C++ library, each once. The tests bind it,
// check the binding, build the shim and compare every file frog bind writes with the expected one.
#pragma once
#include <cstdint>
#include <span>
#include <stdexcept>
#include <string>
#include <string_view>
#include <vector>

namespace cppedges {

enum Color { Red, Green = 5, Blue };
enum class Size : std::int64_t { Small = -1, Huge = 5000000000 };

class Shape {
public:
    virtual ~Shape() = default;
    virtual double area() const = 0;
};

class Counter {
public:
    Counter() = default;
    explicit Counter(std::int32_t start) : count_(start) {}
    void bump(bool twice) { count_ += twice ? 2 : 1; }
    void bump(std::int8_t by, std::uint16_t times) { count_ += by * times; }
    std::int32_t count() const { return count_; }
    Color color() const { return count_ > 3 ? Blue : Red; }
    void paint(Color color) { count_ = color; }
    void rename(const char *name) { name_ = name; }
    const char *label() const { return name_.c_str(); }
    std::string_view view() const { return name_; }
    float half(float value) const { return value / 2; }
    std::uint64_t total(std::span<const std::int64_t> values) const;
    void merge(const Counter &other) { count_ += other.count_; }
    void absorb(Counter *other) { count_ += other->count_; }
    Counter copy() const { return *this; }
    void fill(std::vector<std::int64_t> &out) const { out.push_back(count_); }
    void edit(std::string &text) const { text += "!"; }
    void scribble(std::span<std::int64_t> values) const { values[0] = 0; }
    void raw(std::int32_t *pointer) const { *pointer = count_; }
    std::vector<std::string> names() const { return {}; }
    void names(const std::vector<std::string> &all) { (void)all; }
    std::int32_t *address() { return &count_; }
    Counter operator+(const Counter &other) const { return Counter(count_ + other.count_); }
    template <class T> T as() const { return static_cast<T>(count_); }
    std::int32_t visible = 0;
    class Inner {};
    static std::int64_t limit() { return 100; }
    static std::vector<double> ratios() { return {0.5, 0.25}; }
    std::vector<std::uint8_t> bytes() const { return {1, 2, 3}; }

private:
    std::int32_t count_ = 0;
    std::string name_ = "counter";
    void hidden() {}
};

inline std::uint64_t Counter::total(std::span<const std::int64_t> values) const {
    std::uint64_t sum = 0;
    for (std::int64_t value : values) sum += static_cast<std::uint64_t>(value);
    return sum;
}

class Sealed {
    ~Sealed() = default;
public:
    static Sealed *make();
};

class Skipped {
public:
    int value() const { return 1; }
};

template <class T> class Box {
public:
    T value;
};

template <class T, class U> T convert(U value) { return static_cast<T>(value); }
template <class T> T first(const std::vector<T> &values) {
    if (values.empty()) throw std::out_of_range("first of nothing");
    return values.front();
}

inline std::int64_t twice(std::int64_t value) { return value * 2; }
inline std::int64_t twice(double value) { return static_cast<std::int64_t>(value * 2); }
inline bool is_even(std::int64_t value) { return value % 2 == 0; }
inline void fail(std::int32_t code) {
    if (code == 1) throw std::invalid_argument("one");
    if (code == 2) throw std::bad_alloc();
    if (code == 3) throw 42;
    if (code == 4) throw std::runtime_error("four");
}
inline std::string join(std::string_view left, const std::string &right) { return std::string(left) + right; }
inline std::int64_t unwanted() { return 0; }
inline std::int64_t renamed() { return 9; }
inline Color favorite() { return Green; }
inline long wide(unsigned long value) { return static_cast<long>(value); }

namespace detail {
inline int hidden() { return 0; }
}

namespace nested {
inline std::int32_t deep(std::int32_t value) { return value + 1; }
}

}
