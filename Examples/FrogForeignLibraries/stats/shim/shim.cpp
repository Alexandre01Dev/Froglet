// The extern "C" boundary over ministats. froglet_boundary.hpp comes from frog: every exported function is noexcept
// and runs its body in froglet::guard, so no C++ exception ever unwinds into Froglet.
#include <cstddef>
#include <cstdint>
#include <vector>

#include <froglet_boundary.hpp>
#include "ministats.hpp"

FROGLET_ERRORS(stats)  // int64_t stats_take_error(void)

FROGLET_EXPORT std::int64_t stats_median(const std::int64_t* values, std::size_t count) noexcept {
    return froglet::guard([&] { return ministats::median(std::vector<std::int64_t>(values, values + count)); },
                          std::int64_t{0});
}

FROGLET_EXPORT std::int64_t stats_at(const std::int64_t* values, std::size_t count, std::int64_t index) noexcept {
    return froglet::guard(
        [&] { return ministats::at(std::vector<std::int64_t>(values, values + count), static_cast<std::size_t>(index)); },
        std::int64_t{0});
}
