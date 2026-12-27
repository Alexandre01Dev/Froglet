#include <cstdio>

struct Vertex {
    long long value;
    int next;
};

struct Pair {
    Vertex nodes[2];
    int right;
};

Pair pair(long long x, long long y) {
    Pair graph = {{{x, 1}, {y, 0}}, 1};
    return graph;
}

int main() {
    long long s = 17, sum = 0;
    for (int i = 0; i < 1000000; ++i) {
        s = (s * 48271) % 2147483647;
        Pair graph = pair(s, i);
        sum += graph.nodes[graph.nodes[graph.right].next].value;
    }
    std::printf("%lld\n", sum);
}
