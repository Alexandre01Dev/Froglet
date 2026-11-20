/* nested, idiomatic: a record holding records is a struct holding structs, passed and returned by value. */
#include "froglet-rt.h"

typedef struct Vec {
    int64_t x;
    int64_t y;
} Vec;

typedef struct Body {
    Vec position;
    Vec velocity;
    int64_t mass;
} Body;

static Body advance(Body body, FrogletStatus *status) {
    Vec position = body.position;
    body.position = (Vec){
        froglet_add_i64(position.x, body.velocity.x, status),
        froglet_add_i64(position.y, body.velocity.y, status)
    };
    return body;
}

int64_t hand_written_kernel(int64_t iterations, FrogletStatus *status) {
    Body body = { { 0, 0 }, { 3, -2 }, 5 };
    int64_t checksum = 0;
    for (int64_t index = 0; index < iterations; index++) {
        body = advance(body, status);
        if (body.position.x > 1000)
            body.velocity = (Vec){ -3, body.velocity.y };
        if (body.position.x < 0)
            body.velocity = (Vec){ 3, body.velocity.y };
        if (body.position.y < -1000)
            body.velocity = (Vec){ body.velocity.x, 2 };
        if (body.position.y > 0)
            body.velocity = (Vec){ body.velocity.x, -2 };
        checksum = froglet_add_i64(checksum, froglet_add_i64(body.position.x, body.mass, status), status);
        if (froglet_failed(status))
            return 0;
    }
    return froglet_add_i64(checksum, body.position.y, status);
}
