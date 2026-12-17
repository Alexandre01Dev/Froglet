/* A list and a map held through handles, passed back, shared, retained and released (c-abi.md, "Handles"). */
#include "bag.h"

#include <stdio.h>

int main(void) {
    bag_runtime *runtime = NULL;
    if (bag_runtime_create(&runtime) != BAG_OK)
        return 1;
    bag_List_Int *items = NULL;
    printf("squares: status %d\n", (int)bag_squares(runtime, 5, &items));
    int64_t sum = 0;
    printf("total: status %d, %lld\n", (int)bag_total(runtime, items, &sum), (long long)sum);
    bag_List_Int *same = bag_List_Int_retain(items);
    printf("push through a second handle: status %d\n", (int)bag_push(runtime, same, 100));
    bag_total(runtime, items, &sum);
    printf("total seen through the first: %lld\n", (long long)sum);
    bag_List_Int_release(same);
    bag_Map_String_Int *counts = NULL;
    printf("tally: status %d\n", (int)bag_tally(runtime, "a b a c a", 9, &counts));
    int64_t count = 0;
    printf("count a: status %d, %lld\n", (int)bag_count(runtime, counts, "a", 1, &count), (long long)count);
    bag_status status = bag_total(runtime, (bag_List_Int *)(void *)counts, &sum);
    printf("a map where a list is expected: status %d, code '%s'\n", (int)status, bag_error_code(runtime));
    status = bag_total(runtime, NULL, &sum);
    printf("a NULL list: status %d, message '%s'\n", (int)status, bag_error_message(runtime));
    printf("a NULL result: status %d\n", (int)bag_squares(runtime, 3, NULL));
    bag_Map_String_Int_release(counts);
    bag_List_Int_release(items);
    bag_runtime_destroy(runtime);
    return 0;
}
