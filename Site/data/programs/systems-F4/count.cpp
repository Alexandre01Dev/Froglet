#include <iostream>
#include <thread>
#include <vector>

int count = 0;

void bump(int n) {
    for (int i = 0; i < n; i++) count++;
}

int main() {
    std::vector<std::thread> threads;
    for (int t = 0; t < 4; t++) threads.emplace_back(bump, 200000);
    for (auto &thread : threads) thread.join();
    std::cout << count << " of 800000\n";
}
