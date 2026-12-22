#include "words.h"
#include <map>
#include <stdexcept>
#include <string>

struct Bag {
    std::map<std::string, int> counts;
    std::string joined;
};

Bag *bag_new() { return new Bag(); }
void bag_free(Bag *bag) { delete bag; }

void bag_add(Bag *bag, const char *word) {
    std::string added = word;
    if (added.size() > 12)
        throw std::length_error("a word longer than 12 bytes: " + added);
    bag->counts[added]++;
}

int bag_count(const Bag *bag, const char *word) {
    auto found = bag->counts.find(word);
    return found == bag->counts.end() ? 0 : found->second;
}

const char *bag_join(Bag *bag, const char *between) {
    bag->joined.clear();
    for (const auto &[word, count] : bag->counts)
        bag->joined += (bag->joined.empty() ? "" : between) + word;
    return bag->joined.c_str();
}
