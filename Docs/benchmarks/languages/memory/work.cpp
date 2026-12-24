// The shapes of work.flet in C++: `work <shape>` with one owner (unique_ptr), `work <shape>-counted` with shared_ptr.
#include <cstdio>
#include <deque>
#include <memory>
#include <string>
#include <unordered_map>
#include <vector>

using std::make_shared, std::make_unique, std::shared_ptr, std::unique_ptr, std::vector, std::weak_ptr;

template <template <class...> class P> struct Tree { P<Tree> left, right; };
template <template <class...> class P> struct Link { long value; P<Link> next; };
struct Row { long id, size; };
struct Child { Child *parent; unique_ptr<Child> left, right; };
struct ChildCounted { weak_ptr<ChildCounted> parent; shared_ptr<ChildCounted> left, right; };
struct Both { long value; Both *before; unique_ptr<Both> after; };
struct BothCounted { long value; weak_ptr<BothCounted> before; shared_ptr<BothCounted> after; };

template <class T, template <class...> class P> P<T> make(T value) {
    if constexpr (std::is_same_v<P<T>, shared_ptr<T>>) return make_shared<T>(std::move(value)); else return make_unique<T>(std::move(value));
}
template <template <class...> class P> P<Tree<P>> build(int depth) {
    return depth == 0 ? make<Tree<P>, P>({}) : make<Tree<P>, P>({ build<P>(depth - 1), build<P>(depth - 1) });
}
template <class T> long count(const T &tree) { return tree == nullptr ? 0 : 1 + count(tree->left) + count(tree->right); }
template <template <class...> class P> P<Link<P>> links(long length) {
    P<Link<P>> head;
    for (long i = 0; i < length; i++) head = make<Link<P>, P>({ i, std::move(head) });
    return head;
}
// A long chain is dropped link by link: its destructor would call itself once a link.
template <class T> void drop(T head) { while (head != nullptr) { T next = std::move(head->next); head = std::move(next); } }
long total(const unique_ptr<Link<unique_ptr>> &head) { long sum = 0; for (auto *at = head.get(); at != nullptr; at = at->next.get()) sum += at->value; return sum; }
long total(const shared_ptr<Link<shared_ptr>> &head) { long sum = 0; for (auto at = head; at != nullptr; at = at->next) sum += at->value; return sum; }

template <template <class...> class P> long tree() { long sum = 0; for (int k = 0; k < 32; k++) sum += count(build<P>(14)); return sum; }
template <template <class...> class P> long chain() { long sum = 0; for (int k = 0; k < 100; k++) { auto head = links<P>(10000); sum += total(head) % 1000; drop(std::move(head)); } return sum; }
template <template <class...> class P> long walk() { auto head = links<P>(1000); long sum = 0; for (int k = 0; k < 1000; k++) { sum += total(head) % 1000; __asm__ volatile("" ::: "memory"); } return sum; }
template <template <class...> class P> long objects() {
    long sum = 0;
    for (long k = 0; k < 1000; k++) {
        vector<P<Row>> rows;
        for (long i = 0; i < 1000; i++) rows.push_back(make<Row, P>({ i, k }));
        for (auto &row : rows) sum += row->id + row->size;
    }
    return sum;
}
template <class T, class F> long picked(F view) {
    vector<T> rows;
    for (long i = 0; i < 1000; i++) rows.push_back(T(new Row{ i, 1 }));
    long sum = 0;
    for (long k = 0; k < 1000; k++) {
        vector<decltype(view(rows[0]))> some;
        for (auto &row : rows) some.push_back(view(row));
        sum += some[k]->id;
    }
    return sum;
}
template <template <class...> class P> long map() {
    long sum = 0;
    for (long k = 0; k < 100; k++) {
        std::unordered_map<long, P<Row>> rows;
        for (long i = 0; i < 10000; i++) rows[i * 7] = make<Row, P>({ i, k });
        for (long i = 0; i < 10000; i++) sum += rows.at(i * 7)->size;
    }
    return sum;
}
unique_ptr<Child> grow(Child *parent, int depth) {
    auto made = make_unique<Child>(Child{ parent, {}, {} });
    if (depth > 0) { made->left = grow(made.get(), depth - 1); made->right = grow(made.get(), depth - 1); }
    return made;
}
shared_ptr<ChildCounted> grow(const shared_ptr<ChildCounted> &parent, int depth) {
    auto made = make_shared<ChildCounted>();
    made->parent = parent;
    if (depth > 0) { made->left = grow(made, depth - 1); made->right = grow(made, depth - 1); }
    return made;
}
template <class T> long parent() { long sum = 0; for (int k = 0; k < 32; k++) sum += grow(T(), 14)->left != nullptr; return sum; }
long ring() {
    long sum = 0;
    for (long k = 0; k < 10000; k++) {
        auto first = make_unique<Both>(Both{ k, nullptr, {} });
        Both *last = first.get();
        for (long i = 1; i < 100; i++) { last->after = make_unique<Both>(Both{ i, last, {} }); last = last->after.get(); }
        first->before = last;
        sum += first->before->value;
    }
    return sum;
}
long ring_counted() {
    long sum = 0;
    for (long k = 0; k < 10000; k++) {
        auto first = make_shared<BothCounted>(BothCounted{ k, {}, {} });
        auto last = first;
        for (long i = 1; i < 100; i++) { auto next = make_shared<BothCounted>(BothCounted{ i, last, {} }); last->after = next; last = next; }
        first->before = last;
        sum += first->before.lock()->value;
    }
    return sum;
}
long texts() {
    long sum = 0;
    for (long k = 0; k < 1000; k++) {
        vector<std::string> all;
        for (long i = 0; i < 1000; i++) all.push_back("item " + std::to_string(i + k));
        for (auto &text : all) sum += (long)text.size();
    }
    return sum;
}
template <template <class...> class P> long queue() {
    std::deque<P<Row>> waiting;
    long sum = 0;
    for (long k = 0; k < 1000000; k++) {
        waiting.push_back(make<Row, P>({ k, 1 }));
        if (waiting.size() > 1000) { sum += waiting.front()->size; waiting.pop_front(); }
    }
    return sum;
}

int main(int count_of_arguments, char **arguments) {
    std::string shape = count_of_arguments > 1 ? arguments[1] : "";
    long sum = shape == "tree" ? tree<unique_ptr>() : shape == "tree-counted" ? tree<shared_ptr>()
        : shape == "chain" ? chain<unique_ptr>() : shape == "chain-counted" ? chain<shared_ptr>()
        : shape == "walk" ? walk<unique_ptr>() : shape == "walk-counted" ? walk<shared_ptr>()
        : shape == "objects" ? objects<unique_ptr>() : shape == "objects-counted" ? objects<shared_ptr>()
        : shape == "shared" ? picked<unique_ptr<Row>>([](auto &row) { return row.get(); })
        : shape == "shared-counted" ? picked<shared_ptr<Row>>([](auto &row) { return row; })
        : shape == "map" ? map<unique_ptr>() : shape == "map-counted" ? map<shared_ptr>()
        : shape == "parent" ? parent<Child *>() : shape == "parent-counted" ? parent<shared_ptr<ChildCounted>>()
        : shape == "ring" ? ring() : shape == "ring-counted" ? ring_counted()
        : shape == "texts" ? texts() : shape == "queue" ? queue<unique_ptr>() : shape == "queue-counted" ? queue<shared_ptr>() : 0;
    std::printf("%ld\n", sum);
}
