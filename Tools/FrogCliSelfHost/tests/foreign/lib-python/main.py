"""Every kind of value of club.flet, from Python: what goes and comes, what is refused, what is let go of."""

import copy
import dataclasses
import gc
import threading
import weakref

import club
from club import Bell, ClubError, Ending, Entry, Folder, Game, Level, Member, Named, Spot, Table, Timed


def refused(what, call):
    try:
        print(f"{what}: {call()!r}, which should have been refused")
    except Exception as wrong:
        print(f"{what}: {type(wrong).__name__}: {wrong}")


print(Spot.__doc__, "|", Game.play.__doc__, "|", club.__doc__.splitlines()[0])
print(club.area_float(3), club.area_float_float(2, 5), club.widths(-1, 2, 3, 2**63 - 1, 0.5, True))
print(club.greeting(), "|", club.greeting("Zoé 🐸", 2, True, "ça va"), "|", club.greeting(note="x"))
print(club.turned(Table(Spot(1, 2), False, 1.5)))
print(club.next(None), club.next(Level.CLUB), club.next(Level.MASTER), club.half(9), club.half(None))

kim = Member("Kim", Level.CLUB, None, Spot(3, 4), ["Zoé", "Lou"], {"a": 1, "b": 2})
print(club.promote(kim))
print(club.ratings([kim, club.promote(kim)]), club.levels(iter([kim])), club.by_level({Level.CLUB: ["a", "b"], Level.MASTER: []}))
print([club.told(ending) for ending in club.endings()])
print(club.told(Ending.Match([Ending.Draw, Ending.After(Ending.Win("x"), None)])))
for ending in club.endings():
    match ending:
        case Ending.Draw:
            print("a draw")
        case Ending.Score(points, share):
            print("score", points, share)
print(club.deepest(Folder("a", [], None)) == Folder("a/", [Folder("a", [], None)] * 2, Folder("a", [], None)))

games = club.games(2)
print([type(game).__name__ for game in games], games[1].seconds, games[1].label())
print(club.labels([Entry(games[1], None), Entry(Game.blitz(5), "fast")]))
print(club.busiest(None, None), club.busiest(games[0], None).title)
games[0].play()
games[0].moves += 3
print(club.busiest(games[0], games[1]).moves, Game.limit(), Game.get_made())
clock = Timed("clock", 2.5)
print(clock.title, clock.play(2), club.label_of(clock), isinstance(clock, Game), isinstance(clock, Named))

print(club.each(["a", "Zoé 🐸"], lambda name, place: print(repr(name), place) or len(name)))
print([game.title for game in club.chosen(games, lambda game: isinstance(game, Timed))])
print(club.changed(kim, lambda member: dataclasses.replace(member, rating=(member.rating or 0) + 1)).rating)
print(club.played(lambda: Game("new", 4)), club.played(lambda: None))
print(club.attempt(lambda: None), "|", club.attempt(lambda: 1 / 0), "|", club.attempt(lambda: club.parse("")))
rung = []
bell = Bell(rung.append)
bell.press()
ringer = threading.Thread(target=bell.press)
ringer.start()
ringer.join()
bell.press()
bell.silence()
bell.press()
print(rung)


class Ring:
    def __call__(self, number) -> None:
        pass


ring = Ring()
held = weakref.ref(ring)
bell = Bell(ring)
del ring
print("kept while the bell is:", held() is not None)
del bell
club.half(1)
print("gone with it:", held() is None)
print(club.each(["x"] * 100000, lambda name, place: 1))

print(club.reversed(b"abc\0"), club.reversed(b""), club.lambda_(1, 2), club.parse("four"))

refused("no number", lambda: club.parse(""))
refused("a move back", lambda: clock.play(-1))
refused("an Int8 of 200", lambda: club.widths(200, 0, 0, 0, 0, False))
refused("a UInt64 above the greatest Int", lambda: club.widths(0, 0, 0, 2**63, 0, False))
refused("a UInt64 of -1", lambda: club.widths(0, 0, 0, -1, 0, False))
refused("a text for an int", lambda: club.half("9"))
refused("an int for a text", lambda: club.greeting(3))
refused("an int for a bool", lambda: club.greeting("a", 1, 1))
refused("half a letter", lambda: club.greeting("\ud800"))
refused("a level of 3", lambda: club.next(3))
refused("a member for what has a label", lambda: club.label_of(kim))
refused("one member for several", lambda: club.ratings(kim))
refused("a text for a list", lambda: club.labels("ab"))
refused("a seat of 300", lambda: club.turned(Table(Spot(1, 300), False, 1.5)))
refused("a seat of 300 in a member", lambda: club.promote(Member("Kim", Level.CLUB, None, Spot(3, 300), [], {})))
refused("an ending that is none", lambda: club.told(3))
refused("a list for a map", lambda: club.by_level([1]))
refused("a number for a function", lambda: club.each(["a"], 3))
refused("a function that gives a text", lambda: club.each(["a"], lambda name, place: name))
refused("a function that fails", lambda: club.each(["a"], lambda name, place: {}[name]))
refused("a function of one parameter", lambda: club.each(["a"], lambda name: 1))
refused("a copy of a game", lambda: copy.copy(clock))
refused("a Named made", lambda: Named())
try:
    club.parse("")
except ClubError as wrong:
    print("its code:", wrong.code)
long = "🐸" * 100000
print(club.greeting(long) == f"hello {long}", len(club.reversed(bytes(1000000))))


wrong = []


def work(number):
    for turn in range(2000):
        game = Game(f"g{number}", turn)
        if game.play() != turn + 1 or game.title != f"g{number}":
            wrong.append("a game")
        # A function that calls the library, while the others wait for it.
        if club.each(["a", "b"], lambda name, place: club.half(turn) + place) != turn // 2 * 2 + 1:
            wrong.append("a function")
        try:
            game.play(-1)
        except ClubError as error:
            if error.code != "NO_WAY_BACK":
                wrong.append(error.code)


threads = [threading.Thread(target=work, args=(number,)) for number in range(6)]
for thread in threads:
    thread.start()
for thread in threads:
    thread.join()
gc.collect()
print("6 threads:", len(wrong), "wrong answers")
