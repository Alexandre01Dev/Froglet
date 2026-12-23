#include <iostream>
#include <string>

std::string greet(const std::string *name) { return "Hello " + *name; }

int main() {
    const std::string *who = nullptr;
    std::cout << greet(who) << "\n";
}
