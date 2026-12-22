#include "bag.h"
#include <algorithm>
#include <sstream>
#include <stdexcept>
#include <string>
#include <vector>

struct Bag { std::vector<std::string> words; };
namespace shop { struct Closed : std::runtime_error { using std::runtime_error::runtime_error; }; }

Bag *bag_new() { return new Bag; }
void bag_free(Bag *bag) { delete bag; }
size_t bag_add(Bag *bag, const char *text) {
    std::istringstream words(text);
    std::string word;
    size_t added = 0;
    while (words >> word) {
        if (word.size() > 12) throw std::length_error("a word longer than 12 bytes: " + word);
        bag->words.push_back(word);
        added++;
    }
    std::sort(bag->words.begin(), bag->words.end());
    return added;
}
const char *bag_at(const Bag *bag, size_t index) { return bag->words.at(index).c_str(); }
size_t bag_size(const Bag *bag) { return bag->words.size(); }
void bag_each(const Bag *bag, void (*each)(void *, const char *), void *user) {
    for (const auto &word : bag->words) each(user, word.c_str());
}
int throw_number(int number) { throw number; }
int throw_own() { throw shop::Closed("come back tomorrow"); }
