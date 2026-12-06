#pragma once
#include <algorithm>
#include <cstdint>
#include <stdexcept>
#include <string>
#include <string_view>
#include <vector>
namespace ministats {
enum class Mode { Mean = 0, Median = 1 };
class Bag {
public:
    Bag() = default;
    explicit Bag(std::string name) : name_(std::move(name)) {}
    void add(std::int64_t value) { values_.push_back(value); }
    void add(const std::vector<std::int64_t>& values) { values_.insert(values_.end(), values.begin(), values.end()); }
    std::size_t size() const { return values_.size(); }
    std::int64_t at(std::size_t index) const { return values_.at(index); }
    std::string name() const { return name_; }
    std::vector<std::int64_t> sorted() const { auto v = values_; std::sort(v.begin(), v.end()); return v; }
    static Bag of(std::string_view name) { return Bag(std::string(name)); }
private:
    std::string name_;
    std::vector<std::int64_t> values_;
};
template <class T> T median(std::vector<T> values) {
    if (values.empty()) throw std::invalid_argument("empty");
    std::sort(values.begin(), values.end());
    return values[values.size() / 2];
}
inline std::string greet(const std::string& who) { return "hello " + who; }
}
