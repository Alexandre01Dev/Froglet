#include <stdio.h>

int main(void) {
    int scores[] = {3, 8, 1};
    int place = sizeof scores / sizeof scores[0];
    printf("%d\n", scores[place]);
    return 0;
}
