/* record-list, idiomatic: a growable array of structs per pass, doubled as `add` fills it, scanned, freed. */
#include "froglet-rt.h"

typedef struct Item {
    int64_t id;
    int64_t price;
    int64_t quantity;
} Item;

int64_t hand_written_kernel(int64_t iterations, FrogletStatus *status) {
    int64_t checksum = 0;
    int64_t passes = iterations / 256;
    for (int64_t pass = 0; pass < passes; pass++) {
        int64_t capacity = 4, count = 0;
        Item *items = (Item *)malloc((size_t)capacity * sizeof(Item));
        for (int64_t index = 0; index < 256; index++) {
            if (count == capacity) {
                capacity *= 2;
                items = (Item *)realloc(items, (size_t)capacity * sizeof(Item));
            }
            items[count++] = (Item){
                index,
                froglet_rem_i64(froglet_add_i64(froglet_mul_i64(index, 37, status), pass, status), 101, status),
                index % 5
            };
        }
        int64_t total = 0, best = 0;
        for (int64_t index = 0; index < count; index++) {
            total = froglet_add_i64(total, froglet_mul_i64(items[index].price, items[index].quantity, status), status);
            if (items[index].price > best)
                best = items[index].price;
        }
        checksum = froglet_add_i64(checksum, froglet_add_i64(total, best, status), status);
        free(items);
        if (froglet_failed(status))
            return 0;
    }
    return checksum;
}
