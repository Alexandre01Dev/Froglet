// A header-only C++ library, written for this sample as most are written: templates, the standard library, and
// exceptions for bad input.
#pragma once
#include <algorithm>
#include <cstddef>
#include <stdexcept>
#include <vector>

namespace ministats {

template <class T>
T median(std::vector<T> values) {
    if (values.empty())
        throw std::invalid_argument("the median of nothing");
    std::sort(values.begin(), values.end());
    std::size_t middle = values.size() / 2;
    return values.size() % 2 == 1 ? values[middle] : (values[middle - 1] + values[middle]) / 2;
}

template <class T>
T at(const std::vector<T>& values, std::size_t index) {
    return values.at(index);  // throws std::out_of_range
}

}  // namespace ministats
