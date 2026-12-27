/* host load | host race <0 to 3> <workers> | host refuse */
#include "arity.h"
#include "probe.h"
#include <stdio.h>
#include <stdlib.h>
#include <string.h>
#include <unistd.h>

int main(int argc, char **argv) {
    static const int64_t gives[] = { 27, 12, 7, 8 };
    arity_runtime *rt = NULL;
    int bad = 0;
    alarm(30);
    if (argc < 2 || arity_runtime_create(&rt) != ARITY_OK)
        return 2;
    if (strcmp(argv[1], "load") == 0) {
        for (int life = 0; life < 12; ++life) {
            if (life && arity_runtime_create(&rt) != ARITY_OK)
                return 3;
            if (probe_unset() || probe_track())
                return 4;
            arity_runtime_destroy(rt);
            if (probe_remaining())
                return 5;
        }
        return 0;
    }
    if (probe_unset())
        return 6;
#ifdef REFUSE
    if (strcmp(argv[1], "refuse") == 0 && (bad = probe_refused()) != 0)
        fprintf(stderr, "%d constructions with a wrong count taken, or right ones refused\n", bad);
#else
    if (strcmp(argv[1], "race") == 0) {
        int64_t which = atoi(argv[2]), count = atoi(argv[3]), n = -1;
        if (arity_race(rt, which, count, &n) != ARITY_OK || n != gives[which] * count) {
            fprintf(stderr, "race %d: %lld, %s\n", (int)which, (long long)n, arity_error_message(rt));
            return 2;
        }
        bad = probe_written();
    }
#endif
    arity_runtime_destroy(rt);
    return bad != 0;
}
