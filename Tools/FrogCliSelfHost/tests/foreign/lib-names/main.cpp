#include "names.hpp"
#include <iostream>

using namespace names;

int main() {
    std::cout << std::boolalpha;
    names::Object held;
    held.set_handle(4);
    std::cout << call(1, 2, 3) << " " << names::Object::make(9) << " " << held.object() << " " << Box(held).to_string() << "\n";
    std::cout << bytes({1, 2}, {{"a", 1}}, Path{"x", 5, 1}, {'a', 'b', 'c'}) << " " << bytes({}, {}, std::nullopt, {}) << "\n";
    std::cout << each([](std::int64_t count, std::string text) { return count * 10 + std::int64_t(text.size()); }, Text{{1, 2, 3}, Path{"ab", 0, 0}}, Value{7, true}) << "\n";
    std::cout << keep([] { return std::nullopt; }, held).object() << " " << keep([] { return names::Object(); }, held).object() << "\n";
    const Action some = Action::Go{Kind::Some};
    std::cout << (go(some) == Action(Action::Then{some})) << " " << (go(Action::Stop{}) == Action(Action::Then{Action(Action::Stop{})})) << " " << (go(Action::None{}) == Action(Action::Then{Action(Action::None{})})) << "\n";
    std::cout << options(Option{3, {}}).size() << " " << options(Option{3, {}})[1].box[0].some.value() << " " << !options(Option{std::nullopt, {}})[0].some.has_value() << "\n";
    names::Reader reader;
    Given given;
    Native native;
    std::cout << name("x", Kind::Default) << " " << self(reader, true, 0.5) << " Given Native\n";
}
