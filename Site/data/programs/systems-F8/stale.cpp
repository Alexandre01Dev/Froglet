#include <vector>

void reset(std::vector<int> &scores) {
    int &best = scores[0];
    scores.clear();
    scores.shrink_to_fit();
    best = 10;
}

int main() {
    std::vector<int> scores{3, 8, 1};
    reset(scores);
}
