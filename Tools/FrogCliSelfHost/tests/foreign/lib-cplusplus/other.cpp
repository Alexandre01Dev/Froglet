// The header in a second file of the same program: nothing of it is defined twice.
#include "club.hpp"

std::string from_another_file() { return club::greeting("the other file"); }
