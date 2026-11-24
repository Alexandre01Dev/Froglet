/*
 * main.c — calls the Froglet library scoring.flet from C.
 *
 *     frog build --lib scoring.flet -o build
 *     cc -std=c11 -I build main.c build/libscoring.a -lm -o scores
 *     ./scores
 *
 * Every call returns a status; a result comes back through the last pointer. The error of a failed call is
 * read from the runtime: scoring_error_code() and scoring_error_message().
 */
#include "scoring.h"

#include <stdio.h>
#include <string.h>

static const char *const medals[] = { "gold", "silver", "bronze", "none" };

/* Prints why a call failed, and says whether it did. */
static int failed(scoring_runtime *runtime, scoring_status status, const char *what) {
    if (status == SCORING_OK)
        return 0;
    printf("%s failed (status %d): %s %s\n", what, (int)status, scoring_error_code(runtime),
        scoring_error_message(runtime));
    return 1;
}

int main(void) {
    if (scoring_abi_version() != SCORING_ABI_VERSION) {
        fprintf(stderr, "scoring.h does not match the library it is linked with\n");
        return 1;
    }
    scoring_runtime *runtime = NULL;
    if (scoring_runtime_create(&runtime) != SCORING_OK) {
        fprintf(stderr, "the library did not start: %s\n", scoring_error_message(runtime));
        scoring_runtime_destroy(runtime);
        return 1;
    }

    scoring_Jump first = { 120, 30, true };
    scoring_Jump second = { 150, 10, false };
    int64_t points = 0;
    if (!failed(runtime, scoring_score(runtime, first, &points), "score"))
        printf("first jump: %lld points\n", (long long)points);

    scoring_Jump best = { 0, 0, false };
    if (!failed(runtime, scoring_best(runtime, first, second, &best), "best"))
        printf("best jump: %lld cm, %lld cm high\n", (long long)best.distance, (long long)best.height);

    scoring_Medal medal = scoring_Medal_None;
    if (!failed(runtime, scoring_medal(runtime, points, &medal), "medal"))
        printf("medal: %s\n", medals[medal]);

    /* A String goes in as UTF-8 bytes and a length, and comes back owned by the caller. */
    const char *name = "  froggy  ";
    scoring_string line = { NULL, 0 };
    if (!failed(runtime, scoring_banner(runtime, name, strlen(name), points, &line), "banner")) {
        printf("%s\n", line.utf8);
        scoring_string_free(&line);
    }

    double speed = 0;
    if (!failed(runtime, scoring_speed(runtime, 1.5, 0.5, &speed), "speed"))
        printf("speed: %g m/s\n", speed);

    /* A class is a handle: made by a constructor, used through its methods and fields, then released. */
    scoring_Scorecard *card = NULL;
    if (!failed(runtime, scoring_Scorecard_new(runtime, name, strlen(name), &card), "Scorecard")) {
        int64_t added = 0, jumps = 0, best_points = 0;
        scoring_Scorecard_add(runtime, card, first, &added);
        scoring_Scorecard_add(runtime, card, second, &added);
        scoring_Scorecard_get_jumps(runtime, card, &jumps);
        scoring_Scorecard_get_best(runtime, card, &best_points);
        scoring_string card_name = { NULL, 0 };
        scoring_Scorecard_get_name(runtime, card, &card_name);
        printf("card of %s: %lld jumps, best %lld points\n", card_name.utf8, (long long)jumps, (long long)best_points);
        scoring_string_free(&card_name);
        scoring_Scorecard_release(card);
    }

    /* Failures: a throw in Froglet, and a runtime error. */
    scoring_Jump foul = { -5, 0, false };
    failed(runtime, scoring_score(runtime, foul, &points), "score of a foul");
    int64_t average = 0;
    failed(runtime, scoring_average(runtime, points, 0, &average), "average of no jumps");

    scoring_runtime_destroy(runtime);
    return 0;
}
