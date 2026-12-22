// Every kind of value of club.flet, from C++: what goes and comes, what is refused, what is let go of.
#include "club.hpp"

#include <atomic>
#include <functional>
#include <iostream>
#include <thread>

using namespace club;

std::string from_another_file();

static void refused(const char *what, const std::function<void()> &call) {
    try {
        call();
        std::cout << what << ": should have been refused\n";
    } catch (const Error &wrong) {
        std::cout << what << ": " << wrong.code << ": " << wrong.what() << "\n";
    }
}

int main() {
    std::cout << std::boolalpha << area(3) << " " << area(2, 5) << " " << widths(-1, 2, 3, 4, 0.5f, true) << "\n";
    std::cout << greeting() << " | " << greeting("Zoé 🐸", 2, true, "ça va") << " | " << from_another_file() << "\n";
    const Table turned_table = turned({{1, 2}, false, 1.5f});
    std::cout << turned_table.from.row << " " << int(turned_table.from.seat) << " " << turned_table.open << " " << turned_table.size << "\n";
    std::cout << (next(std::nullopt) == Level::Beginner) << " " << (next(Level::Master) == std::nullopt) << " " << half(9).value() << " " << half(std::nullopt).has_value() << "\n";

    const Member kim{"Kim", Level::Club, std::nullopt, Spot{3, 4}, {"Zoé", "Lou"}, {{"a", 1}, {"b", 2}}};
    const Member promoted = promote(kim);
    std::cout << promoted.name << " " << (promoted.level == Level::Master) << " " << promoted.rating.value() << " " << promoted.seat.has_value() << " " << promoted.friends.back() << " " << promoted.points.at("a") << " " << promoted.points.size() << "\n";
    std::cout << ratings({kim, promoted}).at("KIM").value() << " " << levels({kim, promoted}).size() << " " << by_level({{Level::Club, {"a", "b"}}, {Level::Master, {}}}) << "\n";
    for (const Ending &ending : endings()) std::cout << told(ending) << "; ";
    std::cout << "\n" << told(Ending::Match{{Ending::Draw{}, Ending::After{Ending(Ending::Win{"x"}), std::nullopt}}}) << "\n";
    for (const Ending &ending : endings()) {
        if (const auto *score = std::get_if<Ending::Score>(&ending.kind)) std::cout << "score " << score->value1 << " " << score->value2 << "\n";
    }
    std::cout << (endings() == endings()) << " " << (endings()[0] == endings()[1]) << "\n";
    const Folder folder = deepest(Folder{"a", {}, std::nullopt});
    std::cout << folder.name << " " << folder.inside.size() << " " << (*folder.next)->name << "\n";

    std::vector<Game> played = games(2);
    std::cout << played[0].as_timed().has_value() << " " << played[1].as_timed()->seconds() << " " << played[1].label() << "\n";
    for (const std::string &label : labels({Entry{played[1], std::nullopt}, Entry{Game::blitz(5), "fast"}})) std::cout << label << "; ";
    std::cout << "\n" << busiest(std::nullopt, std::nullopt).has_value() << " " << busiest(played[0], std::nullopt)->title() << "\n";
    played[0].play();
    played[0].set_moves(played[0].moves() + 3);
    std::cout << busiest(played[0], played[1])->moves() << " " << Game::limit() << " " << Game::made() << "\n";
    Timed clock("clock", 2.5);
    Game same = clock;
    std::cout << same.title() << " " << clock.play(2) << " " << same.moves() << " " << label_of(clock) << " " << Named(clock).as_timed().has_value() << "\n";

    std::cout << each({"a", "Zoé 🐸"}, [](std::string name, std::int64_t place) { std::cout << name << " " << place << "\n"; return place + 1; }) << "\n";
    for (Game &game : chosen(played, [](Game game) { return game.as_timed().has_value(); })) std::cout << game.title() << "\n";
    std::cout << changed(kim, [](Member member) { member.rating = member.rating.value_or(0) + 1; return member; }).rating.value() << "\n";
    std::cout << club::played([] { return Game("new", 4); }) << " " << club::played([] { return std::nullopt; }) << "\n";
    std::cout << attempt([] {}) << " | " << attempt([] { throw std::runtime_error("no"); }) << " | " << attempt([] { parse(""); }) << " | " << attempt([] { throw 3; }) << "\n";
    auto rung = std::make_shared<std::vector<std::int64_t>>();
    {
        Bell bell([rung](std::int64_t number) { rung->push_back(number); });
        bell.press();
        std::thread([&bell] { bell.press(); }).join();
        std::cout << rung->size() << " " << rung.use_count() << "\n";
    }
    half(1);
    std::cout << "gone with the bell: " << (rung.use_count() == 1) << "\n";
    try {
        each({"a"}, [](std::string name, std::int64_t) -> std::int64_t { throw std::out_of_range(name); });
    } catch (const std::out_of_range &itself) {
        std::cout << "itself: " << itself.what() << "\n";
    }
    std::cout << each(std::vector<std::string>(100000, "x"), [](const std::string &, std::int64_t) { return 1; }) << "\n";

    const auto bytes = reversed({1, 2, 0});
    std::cout << int(bytes[0]) << int(bytes[1]) << int(bytes[2]) << " " << reversed({}).size() << " " << lambda(1, 2) << " " << parse("four") << "\n";

    refused("no number", [] { parse(""); });
    refused("a move back", [&] { clock.play(-1); });
    refused("a UInt64 above the greatest Int", [] { widths(0, 0, 0, ~std::uint64_t(0), 0, false); });
    refused("half a letter", [] { greeting("\xc3"); });
    refused("a level of 3", [] { next(static_cast<Level>(3)); });
    refused("a level of 3 in a member", [&] { Member wrong = kim; wrong.level = static_cast<Level>(3); promote(wrong); });
    Game moved = std::move(same);
    refused("a game that was moved", [&] { same.play(); });
    std::string many;
    for (int k = 0; k < 100000; k++) many += "🐸";
    std::cout << (greeting(many) == "hello " + many) << " " << reversed(std::vector<std::uint8_t>(1000000)).size() << "\n";

    std::atomic<int> wrong{0};
    std::vector<std::thread> threads;
    for (int number = 0; number < 6; number++) {
        threads.emplace_back([number, &wrong] {
            for (int turn = 0; turn < 3000; turn++) {
                Game game("g" + std::to_string(number), turn);
                const Game copy = game;
                if (game.play() != turn + 1 || copy.title() != "g" + std::to_string(number)) wrong++;
                // A function that calls the library, while the others wait for it.
                if (each({"a", "b"}, [turn](const std::string &, std::int64_t place) { return half(turn).value() + place; }) != turn / 2 * 2 + 1) wrong++;
                try {
                    game.play(-1);
                    wrong++;
                } catch (const Error &error) {
                    if (error.code != "NO_WAY_BACK") wrong++;
                }
            }
        });
    }
    for (std::thread &thread : threads) thread.join();
    std::cout << "6 threads: " << wrong << " wrong answers\n";
}
