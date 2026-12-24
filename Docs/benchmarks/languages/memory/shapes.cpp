// The shapes of shapes.flet on the C++ standard library: unique_ptr for what an object owns, its containers for the rest.
// _Exit at the end: what the destructors do is not what is measured.
#include <cstdint>
#include <cstdio>
#include <cstdlib>
#include <deque>
#include <functional>
#include <map>
#include <memory>
#include <optional>
#include <queue>
#include <string>
#include <unordered_map>
#include <unordered_set>
#include <variant>
#include <vector>

constexpr int64_t COUNT = 1000000;
struct One { int64_t value; };
struct Three { int64_t id; double x, y; };
struct Flags { bool a, b, c, d; };
struct Link { int64_t value; std::unique_ptr<Link> next; };
struct Tree { std::unique_ptr<Tree> left, right; };
struct Point { double x, y; };
struct Item { std::string name; double price; int64_t count; };
struct Circle { double radius; };
struct Box { double width, height; };
using Shape = std::variant<Circle, Box>;
template <typename T> using Owned = std::vector<std::unique_ptr<T>>;

static std::unique_ptr<Tree> build(int depth) {
    auto tree = std::make_unique<Tree>();
    if (depth > 0) { tree->left = build(depth - 1); tree->right = build(depth - 1); }
    return tree;
}
template <typename A, typename B> static void say(A a, B b) { std::printf("%lld %g\n", (long long)a, (double)b); }

int main(int argc, char **argv) {
    const std::string what = argc > 1 ? argv[1] : "empty";
    const std::string line = "a text of about a hundred characters, as a line of a log or of a page has, with a number at its end ";
#define EACH for (int64_t i = 0; i < COUNT; i++)
#define END std::fflush(stdout); std::_Exit(0)
    if (what == "ints") { std::vector<int64_t> all; EACH all.push_back(i); say(all.size(), all[77]); END; }
    if (what == "bools") { std::vector<char> all; EACH all.push_back(i % 3 == 0); say(all.size(), all[77]); END; }
    if (what == "optionals") { std::vector<std::optional<int64_t>> all; EACH all.push_back(i % 3 == 0 ? std::nullopt : std::optional<int64_t>(i)); say(all.size(), *all[77]); END; }
    if (what == "points") { std::vector<Point> all; EACH all.push_back({ i * 0.5, i * 0.25 }); say(all.size(), all[77].x); END; }
    if (what == "ones") { Owned<One> all; EACH all.push_back(std::make_unique<One>(One{ i })); say(all.size(), all[77]->value); END; }
    if (what == "objects") { Owned<Three> all; EACH all.push_back(std::make_unique<Three>(Three{ i, i * 0.5, i * 0.25 })); say(all.size(), all[77]->x); END; }
    if (what == "flags") { Owned<Flags> all; EACH { bool a = i % 2 == 0; all.push_back(std::make_unique<Flags>(Flags{ a, !a, a, !a })); } say(all.size(), all[77]->b); END; }
    if (what == "chain") { std::unique_ptr<Link> head; EACH { auto link = std::make_unique<Link>(Link{ i, std::move(head) }); head = std::move(link); } say(head->value, 0); END; }
    if (what == "tree") { auto top = build(19); say(top->left != nullptr, 0); END; }
    if (what == "records") { Owned<Item> all; EACH all.push_back(std::make_unique<Item>(Item{ "lily", i * 0.5, i })); say(all.size(), all[77]->count); END; }
    if (what == "enums") { Owned<Shape> all; EACH all.push_back(std::make_unique<Shape>(i % 2 ? Shape(Box{ i * 0.5, 2 }) : Shape(Circle{ i * 0.5 }))); say(all.size(), 0); END; }
    if (what == "texts") { std::vector<std::string> all; EACH all.push_back("item " + std::to_string(i)); say(all.size(), all[77].size()); END; }
    if (what == "long-texts") { std::vector<std::string> all; EACH all.push_back(line + std::to_string(i)); say(all.size(), all[77].size()); END; }
    if (what == "lists") { std::vector<std::vector<int64_t>> all; EACH all.push_back({ i, i + 1, i + 2 }); say(all.size(), all[77][1]); END; }
    if (what == "empty-lists") { std::vector<std::vector<int64_t>> all; EACH all.emplace_back(); say(all.size(), all[77].size()); END; }
    if (what == "closures") { std::vector<std::function<int64_t(int64_t)>> all; EACH all.push_back([i](int64_t n) { return n + i; }); say(all.size(), all[77](1)); END; }
    if (what == "map-int") { std::unordered_map<int64_t, int64_t> all; EACH all[i * 7] = i; say(all.size(), all[77]); END; }
    if (what == "map-text") { std::unordered_map<std::string, int64_t> all; EACH all["key " + std::to_string(i)] = i; say(all.size(), all["key 77"]); END; }
    if (what == "set-int") { std::unordered_set<int64_t> all; EACH all.insert(i * 7); say(all.size(), all.count(77)); END; }
    if (what == "deque") { std::deque<int64_t> all; EACH all.push_back(i); say(all.size(), all.front()); END; }
    if (what == "queue") { using Queued = std::pair<double, int64_t>; std::priority_queue<Queued, std::vector<Queued>, std::greater<Queued>> all; EACH all.push({ (double)(i % 1000), i }); say(all.size(), all.top().second); END; }
    if (what == "sorted-map") { std::map<int64_t, int64_t> all; EACH all[i * 7919 % 1000003] = i; say(all.size(), all.begin()->first); END; }
    std::puts("0");
    return 0;
}
