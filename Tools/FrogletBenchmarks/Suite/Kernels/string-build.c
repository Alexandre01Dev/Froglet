/* string-build, idiomatic: one buffer, each digit appended in place with snprintf, and the buffer reset
   rather than replaced — what C does with a string it builds and does not keep. */
#include "froglet-rt.h"
#include <stdio.h>
#include <string.h>

int64_t hand_written_kernel(int64_t iterations, FrogletStatus *status) {
    int64_t checksum = 0;
    char line[96];
    int64_t length = 0;
    for (int64_t index = 0; index < iterations; index++) {
        length += snprintf(line + length, sizeof line - (size_t)length, "%lld", (long long)(index % 10));
        if (length >= 64) {
            const char *nine = (const char *)memchr(line, '9', (size_t)length);
            int64_t position = nine == NULL ? -1 : (int64_t)(nine - line);
            checksum = froglet_add_i64(checksum, froglet_add_i64(position, length, status), status);
            length = 0;
        }
        if (froglet_failed(status))
            return 0;
    }
    return froglet_add_i64(checksum, length, status);
}
