/* Adler-32, the "prebuilt" library of the sample: run-sample.sh compiles it the way a package's CI would, serves the
   binary on localhost and the app downloads it, checked against its SHA-256. */
#include <stddef.h>
#include <stdint.h>

#if defined(_WIN32)
#define ADLER_EXPORT __declspec(dllexport)
#else
#define ADLER_EXPORT __attribute__((visibility("default")))
#endif

ADLER_EXPORT int64_t adler32(const uint8_t *bytes, size_t count) {
    uint32_t a = 1, b = 0;
    for (size_t index = 0; index < count; index++) {
        a = (a + bytes[index]) % 65521u;
        b = (b + a) % 65521u;
    }
    return (int64_t)((b << 16) | a);
}
