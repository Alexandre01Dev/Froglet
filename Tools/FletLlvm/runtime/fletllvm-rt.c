/* The runtime of FletLlvm's programs: main, printing, and the failure codes. It is the smallest piece of
 * Froglet/Native/froglet-rt.h this backend needs; DESIGN.md says how the two meet.
 *
 * The status has froglet-rt.h's FrogletStatus layout, so a function FletLlvm compiles and one the C backend
 * compiles take the same last argument. */
#include <stdbool.h>
#include <stdint.h>
#include <stdio.h>
#include <stdlib.h>

typedef struct FrogletStatus {
    const char *code;
    const char *message;
} FrogletStatus;

/* The failure kinds the IR passes (Ir/Emitter.flet), with the virtual machine's codes and messages. */
void fletllvm_fail(FrogletStatus *status, int32_t kind) {
    if (status->code != NULL)
        return;
    switch (kind) {
    case 1:
        status->code = "FLET2003";
        status->message = "Integer arithmetic overflow.";
        break;
    case 2:
        status->code = "FLET2002";
        status->message = "Division by zero.";
        break;
    case 3:
        status->code = "FLET2505";
        status->message = "A range step cannot be zero.";
        break;
    default:
        status->code = "FLETLLVM9000";
        status->message = "Unknown failure.";
        break;
    }
}

void fletllvm_print_i64(int64_t value) {
    printf("%lld\n", (long long)value);
}

/* The shortest of %.15g, %.16g and %.17g that reads back exactly: the virtual machine prints the shortest text
 * that round-trips (816.9172225971761, where %.17g gives 816.91722259717608). */
void fletllvm_print_f64(double value) {
    char text[64];
    for (int digits = 15; digits <= 17; digits++) {
        snprintf(text, sizeof text, "%.*g", digits, value);
        if (strtod(text, NULL) == value)
            break;
    }
    puts(text);
}

void fletllvm_print_bool(bool value) {
    puts(value ? "true" : "false");
}

/* Emitted by FletLlvm: the top-level code, then main if the program declares a parameterless one. */
int32_t fletllvm_run(FrogletStatus *status);

int main(void) {
    FrogletStatus status = {NULL, NULL};
    fletllvm_run(&status);
    if (status.code != NULL) {
        fflush(stdout);
        fprintf(stderr, "%s: %s\n", status.code, status.message != NULL ? status.message : "");
        return 2;
    }
    return 0;
}
