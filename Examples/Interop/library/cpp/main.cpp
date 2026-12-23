// frog build --lib --for cpp scoring.flet && c++ -std=c++17 -Ibuild/cpp/include cpp/main.cpp build/cpp/lib/libscoring.a -o main && ./main
#include "scoring.hpp"
#include <iostream>

int main() {
    scoring::Card kim("Kim"), lou("Lou");
    std::cout << kim.add({120, 30, true}) << " points for " << kim.player();
    if (kim.medal() == scoring::Medal::Gold) std::cout << " and gold";
    lou.add({80, 5, false});
    std::cout << "\nthe best first:";
    for (const std::string &player : scoring::podium({lou, kim})) std::cout << " " << player;
    std::cout << "\n";
    try {
        lou.add({-5, 0, false});
    } catch (const scoring::Error &foul) {
        std::cout << foul.code << ": " << foul.what() << "\n";
    }
}
