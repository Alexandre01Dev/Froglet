// Every kind of value of club.flet, from Swift: what goes and comes, what is refused, what is let go of.
import CBlocks
import Club

func refused<T>(_ what: String, _ call: () throws -> T) {
    do { print("\(what): \(try call()), which should have been refused") } catch { print("\(what): \(type(of: error)): \(error)") }
}

func shown<T>(_ value: T?) -> String { value.map { "\($0)" } ?? "nil" }

/// An error of this program.
enum Wrong: Error { case name(String) }

final class Ring: @unchecked Sendable { var rung: [Int] = [] }

struct Weak {
    weak var object: Ring?
    init(_ object: Ring) { self.object = object }
}

func values() throws {
    print(try area(size: 3), try area(width: 2, height: 5), try widths(a: -1, b: 2, c: 3, d: 4, e: 0.5, f: true))
    print(try greeting(), "|", try greeting(name: "Zoé 🐸", times: 2, warmly: true, note: "ça va"), "|", try greeting(note: "x"))
    print(try turned(table: Table(from: Spot(row: 1, seat: 2), open: false, size: 1.5)))
    print(shown(try next(level: nil)), shown(try next(level: .club)), shown(try next(level: .master)), shown(try half(n: 9)), shown(try half(n: nil)))

    let kim = Member(name: "Kim", level: .club, seat: Spot(row: 3, seat: 4), friends: ["Zoé", "Lou"], points: ["a": 1, "b": 2])
    let promoted = try promote(member: kim)
    print(promoted.name, promoted.level, shown(promoted.rating), shown(promoted.seat), promoted.friends, promoted.points.sorted { $0.key < $1.key })
    let known = try ratings(members: [kim, promoted])
    print(known.count, shown(known["KIM"]!), known["Kim"]! == nil, try levels(members: [kim, promoted]).map(\.rawValue).sorted(), try byLevel(names: [.club: ["a", "b"], .master: []]))
    print(try endings())
    print(try endings().map { try told(ending: $0) })
    for case .score(let points, let share) in try endings() { print("score", points, share) }
    print(try told(ending: .match([.draw, .after(.win("x"), nil)])))
    var folder = Folder(name: "a", inside: [])
    let deep = try deepest(folder: folder)
    print(deep.name, deep.inside.count, deep.next!.name, deep.next!.next == nil, deep.next! == folder)
    folder.next = deep
    print(folder.next!.next!.name, folder == folder, Set([folder, deep]).count)
    print(try reversed(data: [1, 2, 0]), try reversed(data: []), try lambda(class: 1, import: 2), try parse(text: "four"))
}

func objects() throws {
    let made = try games(count: 2)
    print(made.map { "\(type(of: $0))" }, (made[1] as? Timed)!.seconds, try made[1].label())
    print(try labels(entries: [Entry(game: made[1]), Entry(game: .blitz(minutes: 5), note: "fast")]))
    print(try busiest(a: nil, b: nil) == nil, try busiest(a: made[0], b: nil)!.title)
    try made[0].play()
    made[0].moves += 3
    print(try busiest(a: made[0], b: made[1])!.moves, try Game.limit(), Game.made)
    let clock = try Timed(title: "clock", seconds: 2.5)
    let named: any Named = clock
    print(clock.title, try clock.play(count: 2), try labelOf(named: clock), try named.label(), try busiest(a: clock, b: made[1]) is Timed)
    refused("a move back") { try clock.play(count: -1) }
}

func functions() throws {
    // What a program gives may change what is around it: it runs on the thread that calls.
    var names: [String] = []
    print(try each(names: ["a", "Zoé 🐸"]) { name, place in names.append("\(name) \(place)"); return place + 1 }, names)
    let made = try games(count: 4)
    print(try chosen(games: made) { $0 is Timed }.map(\.title))
    print(shown(try changed(member: Member(name: "Lou", level: .club, friends: [], points: [:])) { member in
        var other = member
        other.rating = (member.rating ?? 0) + 1
        return other
    }.rating))
    print(try played(make: { try Game(title: "new", moves: 4) }), try played(make: { nil }))
    print(try attempt(risky: {}), "|", try attempt(risky: { throw Wrong.name("no") }), "|", try attempt(risky: { _ = try parse(text: "") }))

    // What a function throws comes out as itself.
    do { _ = try each(names: ["Kim"]) { name, _ in throw Wrong.name(name) } } catch Wrong.name(let name) { print("wrong:", name) }
    do { _ = try each(names: ["a"]) { _, _ in throw ClubError(code: "MINE", message: "a zero\0in it") } } catch let own as ClubError { print("an error of a code:", own.code, own.message.debugDescription) }
    refused("then a call as usual") { try parse(text: "") }

    var ring: Ring? = Ring()
    let kept = Weak(ring!)
    var bell: Bell? = try Bell(ring: { [ring] in ring!.rung.append($0) })
    ring = nil
    try bell!.press()
    withUnsafeMutablePointer(to: &bell) { on_a_thread({ try! $0!.assumingMemoryBound(to: Bell?.self).pointee!.press() }, $0) }
    print(kept.object!.rung, "kept with the bell")
    bell = nil
    _ = try half(n: nil)
    print("gone with it:", kept.object == nil)
    print(try each(names: Array(repeating: "x", count: 100000)) { _, _ in 1 })
    func nested(_ depth: Int) throws -> Int { depth == 0 ? try parse(text: "four") : try each(names: ["x"]) { _, _ in try nested(depth - 1) } }
    print(try nested(50))
}

func refusals() throws {
    refused("no number") { try parse(text: "") }
    refused("a UInt64 above the greatest Int") { try widths(a: 0, b: 0, c: 0, d: .max, e: 0, f: false) }
    final class Mine: Named, @unchecked Sendable { func label() -> String { "mine" } }
    refused("an object of this program") { try labelOf(named: Mine()) }
    do { _ = try parse(text: "") } catch let wrong as ClubError where wrong.code == "EMPTY" { print("its code:", wrong.code) }
    let many = String(repeating: "🐸", count: 100000)
    print(try greeting(name: many) == "hello \(many)", try reversed(data: Array(repeating: 0, count: 1000000)).count, try greeting(name: "a\0b") == "hello a\0b", shown(try half(n: .min)))
}

/// 64 tasks, on as many threads as the machine gives, and what each is told of its own errors.
func tasks() async -> Int {
    await withTaskGroup(of: Int.self) { group in
        for number in 0..<64 {
            group.addTask {
                var wrong = 0
                for turn in 0..<300 {
                    do {
                        let game = try Game(title: "g\(number)", moves: turn)
                        if try game.play() != turn + 1 || game.title != "g\(number)" { wrong += 1 }
                        // A function that calls the library, while the others wait for it.
                        if try each(names: ["a", "b"], say: { _, place in try half(n: turn)! + place }) != turn / 2 * 2 + 1 { wrong += 1 }
                        do { _ = try each(names: ["a"]) { _, _ in throw Wrong.name("\(number) \(turn)") }; wrong += 1 } catch Wrong.name(let mine) { if mine != "\(number) \(turn)" { wrong += 1 } }
                        do { try game.play(count: -1); wrong += 1 } catch let error as ClubError { if error.code != "NO_WAY_BACK" { wrong += 1 } }
                    } catch { wrong += 1000 }
                    if turn % 20 == 0 { await Task.yield() }
                }
                return wrong
            }
        }
        return await group.reduce(0, +)
    }
}

func memory() throws {
    _ = try half(n: nil)
    let before = live_blocks()
    for _ in 0..<100000 { _ = try Game(title: "dropped") }
    for _ in 0..<1000 {
        try Bell(ring: { _ in }).press()
        _ = try games(count: 20)
        _ = try? each(names: ["a"]) { _, _ in throw Wrong.name("a") }
        _ = try attempt(risky: { throw Wrong.name("caught by the library") })
    }
    // Threads that end, each with a line to the library of its own, and an error that nobody took.
    for _ in 0..<500 { on_a_thread({ _ in _ = try! attempt(risky: { throw Wrong.name("left") }) }, nil) }
    _ = try half(n: nil)
    print("100000 games, 1000 bells, 500 threads, left:", live_blocks() - before)
}

try values()
try objects()
try functions()
try refusals()
print("64 tasks:", await tasks(), "wrong answers")
try awkward()
try memory()
