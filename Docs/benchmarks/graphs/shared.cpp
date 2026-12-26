#include <cstdio>

struct Node {
    long long value;
    Node *next;
};

long long seed_value(long long x) {
    Node a = {x, 0}, b = {0, &a};
    a.next = &b;
    return b.next->value;
}

int main() {
    long long s = 17, sum = 0;
    for (int batch = 0; batch < 16384; ++batch) {
        s = (s * 48271) % 2147483647;
        int step = 2 * (s % 32) + 1;
        Node nodes[64];
        for (int i = 0; i < 64; ++i) nodes[i].value = seed_value(s + i);
        for (int i = 0; i < 64; ++i) nodes[i].next = &nodes[(i + step) % 64];
        for (int j = 0; j < 16; ++j) {
            s = (s * 48271) % 2147483647;
            nodes[s % 64].next = &nodes[(s / 64) % 64];
        }
        Node *x = &nodes[(s / 4096) % 64], *y = &nodes[(s / 262144) % 64];
        sum += x->next->value;
        x->next = x;
        sum += y->next->next->value;
    }
    std::printf("%lld\n", sum);
}
