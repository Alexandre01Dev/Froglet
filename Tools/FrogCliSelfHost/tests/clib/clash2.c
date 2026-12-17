/* An export declared after a class method of the same name, in a library importing a module with a `score` of its
 * own: each call reaches its own function, told apart by the value returned. */
#include "clash2.h"

#include <stdio.h>

int main(void) {
    clash2_runtime *runtime = NULL;
    if (clash2_runtime_create(&runtime) != CLASH2_OK)
        return 1;
    int64_t value = 0;
    printf("score(5): status %d, %lld\n", (int)clash2_score(runtime, 5, &value), (long long)value);
    printf("total(5): status %d, %lld\n", (int)clash2_total(runtime, 5, &value), (long long)value);
    clash2_Card *card = NULL;
    printf("Card_new: status %d\n", (int)clash2_Card_new(runtime, &card));
    printf("Card_score: status %d, %lld\n", (int)clash2_Card_score(runtime, card, &value), (long long)value);
    clash2_Card_release(card);
    clash2_runtime_destroy(runtime);
    return 0;
}
