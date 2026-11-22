/* FNV-1a over the eight little-endian bytes of each value: a tiny library written for this sample. */
#include <stddef.h>
#include <stdint.h>

#if defined(_WIN32)
#define FNV_EXPORT __declspec(dllexport)
#else
#define FNV_EXPORT __attribute__((visibility("default")))
#endif

FNV_EXPORT int64_t fnv1a64(const int64_t *values, size_t count) {
    uint64_t hash = 14695981039346656037ull;
    for (size_t index = 0; index < count; index++) {
        uint64_t value = (uint64_t)values[index];
        for (int shift = 0; shift < 64; shift += 8) {
            hash ^= (value >> shift) & 0xffu;
            hash *= 1099511628211ull;
        }
    }
    return (int64_t)hash;
}
