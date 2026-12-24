import Words

/// words.flet, a second library in the same program, whose names Swift keeps or has already.
func awkward() throws {
    print(try score(score: Score(points: 1, userId: "abc", userId_: 9)))
    let failure = try error(error: Words.Error(code: 40, message: "text"), err: 2)
    print(failure.code, failure.message ?? "nil", try ptr(string: "n", int64: 5), try empty(a: Empty(), self: []))
    print(try typeProtocol(type: .type, range: 1, switch: 2, len: "len", nil: true, unsafe: 4, runtime: 2, c: 3), Type.self_, Type.allCases.count)

    let grid = try grid(grid: Grid(corners: [Cell(row: 1, column: -300): "a", Cell(row: 2, column: 0): "b"], marks: [Cell(row: 5, column: 0)], by: [true: [nil, Cell(row: 7, column: 0)]]))
    print(grid.corners[Cell(row: 2, column: -300)]!, grid.corners[Cell(row: 3, column: 0)]!, grid.marks, grid.seen == nil, grid.by[true]![0] == nil, grid.by[true]![1]!)
    print(try Words.grid(grid: Grid(corners: [:], marks: [], seen: [Empty()], by: [:])).seen!.count)

    // Always the same, whatever order Swift has.
    let first = try order(map: ["c": 1, "a": 2, "b": 3, "é": 4, "d": 5], set: [10, -2, 3])
    let cells: Set = [Cell(row: 3, column: 0), Cell(row: 1, column: 0), Cell(row: 2, column: 5), Cell(row: 2, column: 0)]
    let names = [Cell(row: 9, column: 0): "z", Cell(row: 4, column: 0): "x", Cell(row: 7, column: 0): "y"]
    print(first, try rows(cells: cells, names: names))
    for text in [Words.String(string: "x", int: 1), Words.String(string: "", int: 0, bytes: [], lines: []), Words.String(string: "", int: 0, bytes: [97, 98], lines: ["", "l"])] {
        print(try strings(it: text), terminator: "; ")
    }
    print()
    if case .optional(.err(let inner)?) = try result(result: .err(Words.Error(code: 1))) { print(inner.code, try result(result: .ok) == .optional(.ok)) }

    var all = try closers()
    for closer in all {
        switch closer {
        case let socket as Socket: print("a socket", socket.url, socket.file, terminator: "; ")
        case let file as File: print(file, terminator: "; ")
        default: print("what the library keeps to itself", try closer.code(), terminator: "; ")
        }
    }
    print(File.openFiles)
    print(try closeAll(closers: all) { closer in
        guard let file = closer as? File, !(file is Socket) else { return closer }
        try file.close()
        return nil
    }, File.openFiles)
    let file = all[0] as! File
    do { try file.close() } catch { print(error, "|", file, "|", try file.string(), try file.read(count: 1), try file.read(from: 0, count: 0) == "") }
    print(try (all[2] as! Socket).fletHeld(held: 1, result: 2, rt: 3), try newFile(func: "made").url, try Socket(url: "s").url)
    all = []
    print(try call(call: { $0 * 2 }, given: { "given" }))
}
