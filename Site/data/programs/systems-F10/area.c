#include <stdio.h>

enum shape { CIRCLE, SQUARE, POINT };

static int area(enum shape s, int size) {
    int result = 0;
    switch (s) {
    case CIRCLE: result = 3 * size * size; break;
    case SQUARE: result = size * size; break;
    }
    return result;
}

int main(void) {
    printf("%d\n", area(POINT, 0));
    return 0;
}
