/* widths, idiomatic: the same exact-width integers as uint8_t, uint16_t, uint32_t and int32_t. Froglet
   computes a mixed expression in a wider type and range-checks the assignment back to the narrow one; the
   checks are written out, though no value here ever fails them. */
#include "froglet-rt.h"

static inline uint8_t narrow_u8(int64_t value, FrogletStatus *status) {
    if (value < 0 || value > UINT8_MAX) {
        froglet_fail(status, FROGLET_OVERFLOW, "Value out of range for UInt8.");
        return 0;
    }
    return (uint8_t)value;
}

static inline uint16_t narrow_u16(int64_t value, FrogletStatus *status) {
    if (value < 0 || value > UINT16_MAX) {
        froglet_fail(status, FROGLET_OVERFLOW, "Value out of range for UInt16.");
        return 0;
    }
    return (uint16_t)value;
}

static inline uint32_t narrow_u32(int64_t value, FrogletStatus *status) {
    if (value < 0 || value > (int64_t)UINT32_MAX) {
        froglet_fail(status, FROGLET_OVERFLOW, "Value out of range for UInt32.");
        return 0;
    }
    return (uint32_t)value;
}

static inline int32_t narrow_i32(int64_t value, FrogletStatus *status) {
    if (value < INT32_MIN || value > INT32_MAX) {
        froglet_fail(status, FROGLET_OVERFLOW, "Value out of range for Int32.");
        return 0;
    }
    return (int32_t)value;
}

int64_t hand_written_kernel(int64_t iterations, FrogletStatus *status) {
    int32_t accumulator = 0;
    uint8_t small = 0;
    uint16_t medium = 0;
    uint32_t large = 0;
    int64_t checksum = 0;
    for (int64_t index = 0; index < iterations; index++) {
        small = narrow_u8(((int64_t)small + 7) % 251, status);
        medium = narrow_u16(((int64_t)medium + (int64_t)small * 3) % 65000, status);
        large = narrow_u32(((int64_t)large + medium) % 4000000000LL, status);
        accumulator = narrow_i32((int64_t)accumulator + medium - 32000, status);
        if (accumulator > 1000000 || accumulator < -1000000) {
            checksum = froglet_add_i64(checksum, accumulator, status);
            accumulator = 0;
        }
        if (froglet_failed(status))
            return 0;
    }
    return checksum + accumulator + small + medium + large;
}
