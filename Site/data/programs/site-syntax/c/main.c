#include <stdbool.h>
#include <stdio.h>

#define DROP(name, least, chance) \
    static bool name(int level, int roll) { return level >= least && roll >= 0 && roll < 100 && roll < chance; }
#include "rewards.def"
#undef DROP

int main(void) {
    printf("%d\n%d\n%d\n", ruby(5, 19), ruby(5, 20), crown(9, 0));
    return 0;
}
